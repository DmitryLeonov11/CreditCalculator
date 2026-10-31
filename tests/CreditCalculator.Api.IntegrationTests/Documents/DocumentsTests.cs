using System.Net;
using System.Net.Http.Json;
using System.Text;
using CreditCalculator.Api.IntegrationTests.Fixtures;
using CreditCalculator.Application.Abstractions;
using CreditCalculator.Application.Contracts;
using CreditCalculator.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CreditCalculator.Api.IntegrationTests.Documents;

[Collection(ApiCollection.Name)]
public class DocumentsTests
{
    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public DocumentsTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task UploadDocument_ForOwnApplication_ReturnsCreatedWithMetadata()
    {
        var (client, applicationId, _) = await CreateClientWithApplicationAsync();
        var storageCountBefore = _factory.DocumentStorage.Count;

        var response = await UploadDocumentAsync(client, applicationId, "passport.pdf", "application/pdf");

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var document = await response.ReadAsAsync<TestDocument>();
        document.Should().NotBeNull();
        document!.ApplicationId.Should().Be(applicationId);
        document.FileName.Should().Be("passport.pdf");
        document.ContentType.Should().StartWith("application/pdf");
        document.SizeBytes.Should().BeGreaterThan(0);
        response.Headers.Location.Should().NotBeNull();
        _factory.DocumentStorage.Count.Should().Be(storageCountBefore + 1);
    }

    [Fact]
    public async Task UploadDocument_ForForeignApplication_ReturnsNotFound()
    {
        var owner = await CreateClientWithApplicationAsync();
        var stranger = await CreateStrangerClientAsync();
        var storageCountBefore = _factory.DocumentStorage.Count;

        var response = await UploadDocumentAsync(stranger, owner.applicationId, "passport.pdf", "application/pdf");

        // Чужая заявка не отличается от несуществующей: путь загрузки по её ID закрыт.
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _factory.DocumentStorage.Count.Should().Be(storageCountBefore);
    }

    [Fact]
    public async Task DownloadDocument_ByOwner_ReturnsUploadedContent()
    {
        var (client, applicationId, _) = await CreateClientWithApplicationAsync();
        var documentId = await UploadAndReadDocumentIdAsync(client, applicationId);

        var response = await client.GetAsync($"/api/v1/applications/{applicationId}/documents/{documentId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/pdf");
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("document-content");
    }

    [Fact]
    public async Task DownloadDocument_ByAnotherClient_ReturnsNotFound()
    {
        var owner = await CreateClientWithApplicationAsync();
        var documentId = await UploadAndReadDocumentIdAsync(owner.client, owner.applicationId);
        var stranger = await CreateStrangerClientAsync();

        var response = await stranger.GetAsync($"/api/v1/applications/{owner.applicationId}/documents/{documentId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteDocument_ByAnotherClient_ReturnsNotFoundAndKeepsDocument()
    {
        var owner = await CreateClientWithApplicationAsync();
        var documentId = await UploadAndReadDocumentIdAsync(owner.client, owner.applicationId);
        var stranger = await CreateStrangerClientAsync();
        var storageCountBefore = _factory.DocumentStorage.Count;

        var response = await stranger.DeleteAsync($"/api/v1/applications/{owner.applicationId}/documents/{documentId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _factory.DocumentStorage.Count.Should().Be(storageCountBefore);
    }

    [Fact]
    public async Task DeleteDocument_ByOwner_RemovesDocumentAndStorageObject()
    {
        var (client, applicationId, _) = await CreateClientWithApplicationAsync();
        var documentId = await UploadAndReadDocumentIdAsync(client, applicationId);
        var storageCountBefore = _factory.DocumentStorage.Count;

        var deleteResponse = await client.DeleteAsync($"/api/v1/applications/{applicationId}/documents/{documentId}");
        var getResponse = await client.GetAsync($"/api/v1/applications/{applicationId}/documents/{documentId}");

        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        getResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _factory.DocumentStorage.Count.Should().Be(storageCountBefore - 1);

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        (await dbContext.Documents.CountAsync(document => document.Id == documentId)).Should().Be(0);
    }

    [Fact]
    public async Task UploadDocument_WithoutFile_ReturnsBadRequest()
    {
        var (client, applicationId, _) = await CreateClientWithApplicationAsync();

        var response = await client.PostAsync($"/api/v1/applications/{applicationId}/documents", null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<(HttpClient client, Guid applicationId, Guid productId)> CreateClientWithApplicationAsync()
    {
        var email = ApiClientExtensions.UniqueEmail();
        var client = _factory.CreateClient();
        client.Authorize(await client.RegisterConfirmedClientAsync(_factory, email));

        await client.PutAsJsonAsync("/api/v1/profile", new UpdateProfileRequest(
            "Иванов Иван Иванович",
            new DateOnly(1990, 5, 15),
            Gender.Male,
            MonthlyIncome: 3000m,
            EmploymentMonths: 36,
            ExistingMonthlyPayments: 0m,
            Dependents: 0));

        var products = await client.GetFromJsonAsync<List<CreditProductResponse>>("/api/v1/products", ApiClientExtensions.JsonOptions);
        var product = products!.First(product => product.Purpose == CreditPurpose.Consumer && product.MinAmount <= 10_000m);

        var response = await client.PostAsJsonAsync(
            "/api/v1/applications",
            new CreateApplicationRequest(product.Id, 10_000m, 12));
        response.EnsureSuccessStatusCode();
        var application = await response.ReadAsAsync<TestApplicationId>();

        return (client, application!.Id, product.Id);
    }

    private async Task<HttpClient> CreateStrangerClientAsync()
    {
        var client = _factory.CreateClient();
        client.Authorize(await client.RegisterConfirmedClientAsync(_factory, ApiClientExtensions.UniqueEmail()));
        return client;
    }

    private static async Task<HttpResponseMessage> UploadDocumentAsync(
        HttpClient client,
        Guid applicationId,
        string fileName,
        string contentType)
    {
        using var content = new MultipartFormDataContent
        {
            {
                new StringContent("document-content", Encoding.UTF8, contentType),
                "file",
                fileName
            }
        };

        return await client.PostAsync($"/api/v1/applications/{applicationId}/documents", content);
    }

    private static async Task<Guid> UploadAndReadDocumentIdAsync(HttpClient client, Guid applicationId)
    {
        var response = await UploadDocumentAsync(client, applicationId, "passport.pdf", "application/pdf");
        response.EnsureSuccessStatusCode();
        var document = await response.ReadAsAsync<TestDocument>();
        return document!.Id;
    }

    private sealed record TestDocument(
        Guid Id,
        Guid ApplicationId,
        string FileName,
        string ContentType,
        long SizeBytes,
        string? Description,
        DateTimeOffset UploadedAt);

    private sealed record TestApplicationId(Guid Id);
}