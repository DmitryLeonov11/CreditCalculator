namespace CreditCalculator.Application.Contracts;

public sealed record DocumentResponse(
    Guid Id,
    Guid ApplicationId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string? Description,
    DateTimeOffset UploadedAt);