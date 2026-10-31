using System.Net;
using CreditCalculator.Api.Authentication;
using CreditCalculator.Application.Abstractions;
using CreditCalculator.Application.Contracts;
using CreditCalculator.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CreditCalculator.Api.Controllers;

[ApiController]
[Route("api/v1/applications/{applicationId:guid}/documents")]
[Authorize(Policy = AuthorizationPolicies.ClientOnly)]
public sealed class ApplicationDocumentsController : ControllerBase
{
    private const long MaxDocumentSizeBytes = 10 * 1024 * 1024;

    private readonly IAppDbContext _dbContext;
    private readonly IDocumentStorageService _documentStorage;

    public ApplicationDocumentsController(IAppDbContext dbContext, IDocumentStorageService documentStorage)
    {
        _dbContext = dbContext;
        _documentStorage = documentStorage;
    }

    [HttpPost]
    [RequestSizeLimit(MaxDocumentSizeBytes)]
    public async Task<IActionResult> UploadDocument(
        Guid applicationId,
        IFormFile file,
        [FromForm] string? description,
        CancellationToken cancellationToken)
    {
        if (file.Length == 0)
            return BadRequest("Файл не выбран.");
        if (string.IsNullOrWhiteSpace(file.ContentType))
            return BadRequest("Не указан тип файла.");
        if (description is { Length: > 1000 })
            return BadRequest("Описание не должно превышать 1000 символов.");

        // Заявка должна принадлежать текущему пользователю: чужую заявку по её ID не принять.
        var ownsApplication = await _dbContext.Applications
            .AsNoTracking()
            .AnyAsync(application => application.Id == applicationId && application.UserId == User.GetUserId(), cancellationToken);
        if (!ownsApplication)
            return NotFound("Заявка не найдена.");

        // Только имя файла, без каталогов: пользовательский ввод не должен формировать путь хранения.
        var fileName = Path.GetFileName(file.FileName);

        await using var stream = file.OpenReadStream();
        var storagePath = await _documentStorage.UploadDocumentAsync(
            applicationId.ToString(),
            fileName,
            file.ContentType,
            stream,
            cancellationToken);

        var document = new Document
        {
            Id = Guid.CreateVersion7(),
            ApplicationId = applicationId,
            FileName = fileName,
            ContentType = file.ContentType,
            SizeBytes = file.Length,
            StoragePath = storagePath,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            UploadedAt = DateTime.UtcNow
        };
        _dbContext.Documents.Add(document);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Created(
            $"/api/v1/applications/{applicationId}/documents/{document.Id}",
            ToResponse(document));
    }

    [HttpGet("{documentId:guid}")]
    public async Task<IActionResult> DownloadDocument(
        Guid applicationId,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        // Документ ищем вместе с проверкой владельца заявки: доступ идёт по documentId,
        // а не по пользовательскому пути в хранилище, иначе можно читать и удалять чужие файлы.
        var document = await FindOwnedDocumentAsync(applicationId, documentId, cancellationToken);
        if (document is null)
            return NotFound("Документ не найден.");

        var stream = await _documentStorage.DownloadDocumentAsync(document.StoragePath, cancellationToken);
        if (stream is null)
            return NotFound("Документ не найден.");

        return File(stream, document.ContentType, document.FileName);
    }

    [HttpDelete("{documentId:guid}")]
    public async Task<IActionResult> DeleteDocument(
        Guid applicationId,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var document = await FindOwnedDocumentAsync(applicationId, documentId, cancellationToken);
        if (document is null)
            return NotFound("Документ не найден.");

        await _documentStorage.DeleteDocumentAsync(document.StoragePath, cancellationToken);

        _dbContext.Documents.Remove(document);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    private async Task<Document?> FindOwnedDocumentAsync(Guid applicationId, Guid documentId, CancellationToken cancellationToken) =>
        await _dbContext.Documents
            .AsNoTracking()
            .Include(document => document.Application)
            .FirstOrDefaultAsync(document =>
                document.Id == documentId
                && document.ApplicationId == applicationId
                && document.Application.UserId == User.GetUserId(),
                cancellationToken);

    private static DocumentResponse ToResponse(Document document) => new(
        document.Id,
        document.ApplicationId,
        document.FileName,
        document.ContentType,
        document.SizeBytes,
        document.Description,
        new DateTimeOffset(document.UploadedAt, TimeSpan.Zero));
}