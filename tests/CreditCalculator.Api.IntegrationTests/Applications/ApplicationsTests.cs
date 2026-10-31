using System.Net;
using System.Net.Http.Json;
using System.IO.Compression;
using CreditCalculator.Application.Abstractions;
using CreditCalculator.Api.IntegrationTests.Fixtures;
using CreditCalculator.Application.Contracts;
using CreditCalculator.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CreditCalculator.Api.IntegrationTests.Applications;

[Collection(ApiCollection.Name)]
public class ApplicationsTests
{
    private static readonly UpdateProfileRequest ValidProfile = new(
        "Иванов Иван Иванович",
        new DateOnly(1990, 5, 15),
        Gender.Male,
        MonthlyIncome: 2500.50m,
        EmploymentMonths: 36,
        ExistingMonthlyPayments: 300m,
        Dependents: 1);

    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public ApplicationsTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GetApplications_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync("/api/v1/applications");
        var pdfResponse = await _client.GetAsync($"/api/v1/applications/{Guid.NewGuid()}/schedule/pdf");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        pdfResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateApplication_ReturnsApplicationWithProductRateAndSnapshot()
    {
        var clientEmail = ApiClientExtensions.UniqueEmail();
        var client = await CreateClientWithProfileAsync(clientEmail);
        var product = await GetConsumerProductAsync(client);

        var response = await client.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(product.Id, 20_000m, 24));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var application = await response.ReadAsAsync<TestApplication>();
        application.Should().NotBeNull();
        application!.CreditProductId.Should().Be(product.Id);
        application.ProductName.Should().Be(product.Name);
        application.Amount.Should().Be(20_000m);
        application.TermMonths.Should().Be(24);
        application.InterestRate.Should().Be(product.BaseRate);
        application.Status.Should().Be("Rejected");
        application.Score.Should().BeInRange(0, 100);
        application.IncomeAtApply.Should().Be(2500.50m);
        application.ExistingPaymentsAtApply.Should().Be(300m);
        application.AgeAtApply.Should().Be(36);
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var savedApplication = await dbContext.Applications
            .AsNoTracking()
            .AsSplitQuery()
            .Include(item => item.StatusHistory)
            .Include(item => item.ScoringResults)
            .SingleAsync(item => item.Id == application.Id);
        savedApplication.BirthDateAtApply.Should().Be(new DateOnly(1990, 5, 15));
        savedApplication.GenderAtApply.Should().Be(Gender.Male);
        savedApplication.Score.Should().Be(application.Score);
        savedApplication.ScoringResults.Should().HaveCount(6);
        application.StatusHistory.Select(entry => entry.ToStatus).Should().Equal("Submitted", "Scoring", "Rejected");
        application.StatusHistory[0].FromStatus.Should().Be("Draft");
        _factory.EmailSender.CountEmails(clientEmail).Should().Be(2);
        _factory.EmailSender.HasEmailContaining(clientEmail, "отклонена").Should().BeTrue();
    }

    [Fact]
    public async Task CreateApplication_WithSameIdempotencyKey_ReturnsTheSameApplication()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);
        var request = new CreateApplicationRequest(product.Id, 10_000m, 12);
        var key = Guid.NewGuid().ToString("N");

        var firstResponse = await PostWithIdempotencyKeyAsync(client, request, key);
        var secondResponse = await PostWithIdempotencyKeyAsync(client, request, key);

        firstResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        secondResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var first = await firstResponse.ReadAsAsync<TestApplication>();
        var second = await secondResponse.ReadAsAsync<TestApplication>();
        second!.Id.Should().Be(first!.Id);

        var page = await (await client.GetAsync("/api/v1/applications")).ReadAsAsync<TestPagedApplication>();
        page!.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task GetApplications_ReturnsOnlyOwnApplications_WithPagination()
    {
        var owner = await CreateClientWithProfileAsync();
        var stranger = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(owner);

        var firstResponse = await owner.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(product.Id, 10_000m, 12));
        firstResponse.EnsureSuccessStatusCode();
        var first = await firstResponse.ReadAsAsync<TestApplication>();
        var secondResponse = await owner.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(product.Id, 15_000m, 18));
        secondResponse.EnsureSuccessStatusCode();
        var second = await secondResponse.ReadAsAsync<TestApplication>();

        var strangerResponse = await stranger.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(product.Id, 8_000m, 6));
        strangerResponse.EnsureSuccessStatusCode();

        var ownerPage = await (await owner.GetAsync("/api/v1/applications?page=1&pageSize=2")).ReadAsAsync<TestPagedApplication>();
        ownerPage!.Page.Should().Be(1);
        ownerPage.PageSize.Should().Be(2);
        ownerPage.TotalCount.Should().Be(2);
        ownerPage.Items.Select(item => item.Id).Should().Equal([second!.Id, first!.Id]);

        var strangerPage = await (await stranger.GetAsync("/api/v1/applications")).ReadAsAsync<TestPagedApplication>();
        strangerPage!.TotalCount.Should().Be(1);
        strangerPage.Items.Should().NotContain(item => item.Id == first.Id);
    }

    [Fact]
    public async Task GetApplication_OtherClientCannotReadOrWithdrawIt()
    {
        var owner = await CreateClientWithProfileAsync();
        var stranger = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(owner);
        var createResponse = await owner.PostAsJsonAsync(
            "/api/v1/applications",
            new CreateApplicationRequest(product.Id, 10_000m, 12));
        createResponse.EnsureSuccessStatusCode();
        var application = await createResponse.ReadAsAsync<TestApplication>();
        var applicationId = application!.Id;

        var ownerGetResponse = await owner.GetAsync($"/api/v1/applications/{applicationId}");
        var getResponse = await stranger.GetAsync($"/api/v1/applications/{applicationId}");
        var withdrawResponse = await stranger.PostAsync($"/api/v1/applications/{applicationId}/withdraw", content: null);

        ownerGetResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        getResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        withdrawResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WithdrawApplication_ChangesStatusAndAddsHistory()
    {
        var clientEmail = ApiClientExtensions.UniqueEmail();
        var client = await CreateClientWithProfileAsync(clientEmail);
        var profileResponse = await client.PutAsJsonAsync("/api/v1/profile", ValidProfile with
        {
            MonthlyIncome = 3000m,
            ExistingMonthlyPayments = 0m,
            Dependents = 0
        });
        profileResponse.EnsureSuccessStatusCode();
        var product = await GetConsumerProductAsync(client);
        var createResponse = await client.PostAsJsonAsync(
            "/api/v1/applications",
            new CreateApplicationRequest(product.Id, 45_000m, 60));
        createResponse.EnsureSuccessStatusCode();
        var application = await createResponse.ReadAsAsync<TestApplication>();
        application!.Status.Should().Be("UnderReview");

        var withdrawResponse = await client.PostAsync($"/api/v1/applications/{application.Id}/withdraw", content: null);

        withdrawResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var withdrawn = await withdrawResponse.ReadAsAsync<TestApplication>();
        withdrawn!.Status.Should().Be("Withdrawn");
        withdrawn.StatusHistory.Should().Contain(entry => entry.ToStatus == "Withdrawn");
        _factory.EmailSender.CountEmails(clientEmail).Should().Be(3);
        _factory.EmailSender.HasEmailContaining(clientEmail, "отозвана").Should().BeTrue();
    }

    [Fact]
    public async Task CreateApplication_IdempotencyKeyTooLong_ReturnsBadRequest()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);
        var key = new string('a', 129);

        var response = await PostWithIdempotencyKeyAsync(
            client,
            new CreateApplicationRequest(product.Id, 10_000m, 12),
            key);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateApplication_IdempotencyKeyUsedByAnotherClient_ReturnsNotFound()
    {
        var owner = await CreateClientWithProfileAsync();
        var stranger = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(owner);
        var key = Guid.NewGuid().ToString("N");
        var request = new CreateApplicationRequest(product.Id, 10_000m, 12);

        var ownerResponse = await PostWithIdempotencyKeyAsync(owner, request, key);
        ownerResponse.StatusCode.Should().Be(HttpStatusCode.Created);

        var strangerResponse = await PostWithIdempotencyKeyAsync(stranger, request, key);

        strangerResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateApplication_SameIdempotencyKeyDifferentBody_ReturnsConflict()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);
        var key = Guid.NewGuid().ToString("N");

        var firstResponse = await PostWithIdempotencyKeyAsync(
            client,
            new CreateApplicationRequest(product.Id, 10_000m, 12),
            key);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.Created);

        var secondResponse = await PostWithIdempotencyKeyAsync(
            client,
            new CreateApplicationRequest(product.Id, 11_000m, 12),
            key);

        secondResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateApplication_AmountOutsideProductLimits_ReturnsBadRequest()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);

        var response = await client.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(product.Id, product.MinAmount - 1m, 12));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateApplication_UnknownProduct_ReturnsNotFound()
    {
        var client = await CreateClientWithProfileAsync();

        var response = await client.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(Guid.NewGuid(), 10_000m, 12));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateApplication_SameIdempotencyKeyInParallel_CreatesOneApplicationAndAnswersBoth()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);
        var request = new CreateApplicationRequest(product.Id, 12_000m, 12);
        var key = Guid.NewGuid().ToString("N");

        // Гонка упирается в уникальный ключ IdempotencyKeys: побеждает один запрос,
        // второй получает replay уже созданной заявки, а не 500 и не дубль.
        var responses = await Task.WhenAll(
            PostWithIdempotencyKeyAsync(client, request, key),
            PostWithIdempotencyKeyAsync(client, request, key));

        responses.Should().OnlyContain(response =>
            response.StatusCode == HttpStatusCode.Created || response.StatusCode == HttpStatusCode.OK);
        responses.Count(response => response.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);

        var applications = new List<TestApplication>();
        foreach (var response in responses)
        {
            applications.Add((await response.ReadAsAsync<TestApplication>())!);
        }
        applications.Should().OnlyContain(application => application.Id == applications[0].Id);

        var page = await (await client.GetAsync("/api/v1/applications")).ReadAsAsync<TestPagedApplication>();
        page!.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task CreateApplication_WithoutProfile_ReturnsNotFound()
    {
        var client = _factory.CreateClient();
        client.Authorize(await client.RegisterConfirmedClientAsync(_factory, ApiClientExtensions.UniqueEmail()));
        var product = await GetConsumerProductAsync(client);

        var response = await client.PostAsJsonAsync("/api/v1/applications", new CreateApplicationRequest(product.Id, 10_000m, 12));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetEmployeeApplications_FiltersSortsAndPaginates()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);
        var created = new List<TestApplication>();
        foreach (var amount in new[] { 8_000m, 12_000m, 15_000m })
        {
            var response = await client.PostAsJsonAsync(
                "/api/v1/applications",
                new CreateApplicationRequest(product.Id, amount, 24));
            response.EnsureSuccessStatusCode();
            created.Add((await response.ReadAsAsync<TestApplication>())!);
        }

        var employee = await CreateEmployeeClientAsync();
        var from = Uri.EscapeDataString(created[0].CreatedAt.ToString("O"));
        var to = Uri.EscapeDataString(created[^1].CreatedAt.ToString("O"));
        var page = await (await employee.GetAsync(
            $"/api/v1/employee/applications?minAmount=8000&maxAmount=15000&createdFrom={from}&createdTo={to}&minScore=0&maxScore=100&sortBy=Amount&descending=false&page=1&pageSize=2"))
            .ReadAsAsync<TestPagedEmployeeApplication>();

        page.Should().NotBeNull();
        page!.TotalCount.Should().Be(3);
        page.Page.Should().Be(1);
        page.PageSize.Should().Be(2);
        page.Items.Select(item => item.Amount).Should().Equal(8_000m, 12_000m);

        var exactFilter = await (await employee.GetAsync(
            $"/api/v1/employee/applications?minAmount={created[1].Amount}&maxAmount={created[1].Amount}&minScore={created[1].Score}&maxScore={created[1].Score}&status={created[1].Status}&sortBy=CreatedAt&createdFrom={Uri.EscapeDataString(created[1].CreatedAt.ToString("O"))}&createdTo={Uri.EscapeDataString(created[1].CreatedAt.ToString("O"))}"))
            .ReadAsAsync<TestPagedEmployeeApplication>();
        exactFilter!.TotalCount.Should().Be(1);
        exactFilter.Items.Single().Id.Should().Be(created[1].Id);
    }

    [Fact]
    public async Task GetEmployeeApplication_ReturnsScoringBreakdownAndProposedSchedule()
    {
        var client = await CreateClientWithProfileAsync();
        var product = await GetConsumerProductAsync(client);
        var createResponse = await client.PostAsJsonAsync(
            "/api/v1/applications",
            new CreateApplicationRequest(product.Id, 10_000m, 12));
        createResponse.EnsureSuccessStatusCode();
        var application = (await createResponse.ReadAsAsync<TestApplication>())!;

        var employee = await CreateEmployeeClientAsync();
        var response = await employee.GetAsync($"/api/v1/employee/applications/{application.Id}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var details = await response.ReadAsAsync<TestEmployeeApplicationDetails>();

        details.Should().NotBeNull();
        details!.Application.Id.Should().Be(application.Id);
        details.ScoringResults.Should().HaveCount(6);
        details.ProposedSchedule.Schedule.Payments.Should().HaveCount(application.TermMonths);
        details.ProposedSchedule.FirstPaymentDate.Should().Be(DateOnly.FromDateTime(application.CreatedAt.UtcDateTime).AddMonths(1));
        details.ProposedSchedule.Schedule.Payments[^1].RemainingBalance.Should().Be(0m);
    }

    [Fact]
    public async Task ApproveApplication_UpdatesTermsAndPersistsPaymentSchedule()
    {
        var clientEmail = ApiClientExtensions.UniqueEmail();
        var client = await CreateClientWithProfileAsync(clientEmail);
        var application = await CreateUnderReviewApplicationAsync(client);
        _factory.EmailSender.CountEmails(clientEmail).Should().Be(2);
        var unavailableScheduleResponse = await client.GetAsync($"/api/v1/applications/{application.Id}/schedule");
        var unavailablePdfResponse = await client.GetAsync($"/api/v1/applications/{application.Id}/schedule/pdf");
        unavailableScheduleResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
        unavailablePdfResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var employee = await CreateEmployeeClientAsync();
        var request = new ApproveApplicationRequest(40_000m, 48, 12m, "Одобрено на изменённых условиях.");

        var response = await employee.PostAsJsonAsync(
            $"/api/v1/employee/applications/{application.Id}/approve",
            request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await response.ReadAsAsync<TestApplication>();
        approved.Should().NotBeNull();
        approved!.Status.Should().Be("Approved");
        approved.Amount.Should().Be(request.Amount);
        approved.TermMonths.Should().Be(request.TermMonths);
        approved.InterestRate.Should().Be(request.InterestRate);
        approved.StatusHistory.Should().Contain(entry =>
            entry.ToStatus == "Approved" && entry.Comment == request.Comment);
        _factory.EmailSender.CountEmails(clientEmail).Should().Be(3);
        _factory.EmailSender.HasEmailContaining(clientEmail, "одобрена").Should().BeTrue();

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var schedule = await dbContext.PaymentSchedules
            .AsNoTracking()
            .Include(item => item.Payments)
            .SingleAsync(item => item.ApplicationId == application.Id);
        schedule.FirstPaymentDate.Should().Be(DateOnly.FromDateTime(application.CreatedAt.UtcDateTime).AddMonths(1));
        schedule.Payments.Should().HaveCount(request.TermMonths);
        schedule.Payments.Sum(payment => payment.PrincipalPart).Should().Be(request.Amount);
        schedule.Payments.OrderBy(payment => payment.Number).Last().RemainingBalance.Should().Be(0m);

        var scheduleResponse = await client.GetAsync($"/api/v1/applications/{application.Id}/schedule");
        scheduleResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var persistedSchedule = await scheduleResponse.ReadAsAsync<TestApplicationSchedule>();
        persistedSchedule.Should().NotBeNull();
        persistedSchedule!.FirstPaymentDate.Should().Be(schedule.FirstPaymentDate);
        persistedSchedule.Schedule.Payments.Should().HaveCount(request.TermMonths);
        persistedSchedule.Schedule.TotalPaid.Should().Be(schedule.TotalPaid);

        var pdfResponse = await client.GetAsync($"/api/v1/applications/{application.Id}/schedule/pdf");
        pdfResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        pdfResponse.Content.Headers.ContentType?.MediaType.Should().Be("application/pdf");
        pdfResponse.Content.Headers.ContentDisposition?.FileNameStar.Should().Contain("schedule.pdf");
        var pdf = await pdfResponse.Content.ReadAsByteArrayAsync();
        System.Text.Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");

        var excelResponse = await client.GetAsync($"/api/v1/applications/{application.Id}/schedule/excel");
        excelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        excelResponse.Content.Headers.ContentType?.MediaType.Should()
            .Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        var excel = await excelResponse.Content.ReadAsByteArrayAsync();
        await using (var excelStream = new MemoryStream(excel))
        using (var archive = new ZipArchive(excelStream, ZipArchiveMode.Read))
        {
            archive.GetEntry("xl/worksheets/sheet1.xml").Should().NotBeNull();
            archive.GetEntry("xl/workbook.xml").Should().NotBeNull();
        }

        var stranger = await CreateClientWithProfileAsync();
        var strangerResponse = await stranger.GetAsync($"/api/v1/applications/{application.Id}/schedule");
        var strangerPdfResponse = await stranger.GetAsync($"/api/v1/applications/{application.Id}/schedule/pdf");
        var strangerExcelResponse = await stranger.GetAsync($"/api/v1/applications/{application.Id}/schedule/excel");
        strangerResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        strangerPdfResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        strangerExcelResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ConcurrentDecisionsOnSameApplication_ReturnConflictForOneRequest()
    {
        var client = await CreateClientWithProfileAsync();
        var application = await CreateUnderReviewApplicationAsync(client);
        var firstEmployee = await CreateEmployeeClientAsync();
        var secondEmployee = await CreateEmployeeClientAsync();
        var approveUrl = $"/api/v1/employee/applications/{application.Id}/approve";
        var rejectUrl = $"/api/v1/employee/applications/{application.Id}/reject";

        var responses = await Task.WhenAll(
            firstEmployee.PostAsJsonAsync(approveUrl, new ApproveApplicationRequest(40_000m, 48, 12m, "Одобрено.")),
            secondEmployee.PostAsJsonAsync(rejectUrl, new RejectApplicationRequest("Отклонено.")));

        responses.Select(response => response.StatusCode).Should().ContainSingle(status => status == HttpStatusCode.OK);
        responses.Select(response => response.StatusCode).Should().ContainSingle(status => status == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task EmployeeStatistics_ReturnsAggregatesForSelectedPeriod()
    {
        var client = await CreateClientWithProfileAsync();
        var firstApplication = await CreateUnderReviewApplicationAsync(client);
        var secondApplication = await CreateUnderReviewApplicationAsync(client);
        var employee = await CreateEmployeeClientAsync();

        var approvalResponse = await employee.PostAsJsonAsync(
            $"/api/v1/employee/applications/{firstApplication.Id}/approve",
            new ApproveApplicationRequest(40_000m, 48, 12m, "Одобрено."));
        approvalResponse.EnsureSuccessStatusCode();

        var from = Uri.EscapeDataString(firstApplication.CreatedAt.ToString("O"));
        var to = Uri.EscapeDataString(secondApplication.CreatedAt.ToString("O"));
        var response = await employee.GetAsync($"/api/v1/employee/statistics?from={from}&to={to}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var statistics = await response.ReadAsAsync<TestEmployeeStatistics>();
        statistics.Should().NotBeNull();
        statistics!.TotalApplications.Should().Be(2);
        statistics.ApprovedApplications.Should().Be(1);
        statistics.ApprovalRate.Should().Be(50m);
        statistics.AverageAmount.Should().Be(42_500m);
        statistics.AverageTermMonths.Should().Be(54m);
        secondApplication.Status.Should().Be("UnderReview");
    }

    [Fact]
    public async Task RejectApplication_RequiresAndPersistsComment()
    {
        var clientEmail = ApiClientExtensions.UniqueEmail();
        var client = await CreateClientWithProfileAsync(clientEmail);
        var application = await CreateUnderReviewApplicationAsync(client);
        var employee = await CreateEmployeeClientAsync();
        var rejectUrl = $"/api/v1/employee/applications/{application.Id}/reject";

        var invalidResponse = await employee.PostAsJsonAsync(rejectUrl, new RejectApplicationRequest(string.Empty));

        invalidResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unchanged = await (await client.GetAsync($"/api/v1/applications/{application.Id}"))
            .ReadAsAsync<TestApplication>();
        unchanged!.Status.Should().Be("UnderReview");

        const string comment = "Недостаточный подтверждённый доход.";
        var response = await employee.PostAsJsonAsync(rejectUrl, new RejectApplicationRequest(comment));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = await response.ReadAsAsync<TestApplication>();
        rejected!.Status.Should().Be("Rejected");
        rejected.StatusHistory.Should().Contain(entry => entry.ToStatus == "Rejected" && entry.Comment == comment);
        _factory.EmailSender.CountEmails(clientEmail).Should().Be(3);
        _factory.EmailSender.HasEmailContaining(clientEmail, "отклонена").Should().BeTrue();
    }

    [Fact]
    public async Task EmployeeApplicationEndpoints_RejectClientRole()
    {
        var client = await CreateClientWithProfileAsync();

        var listResponse = await client.GetAsync("/api/v1/employee/applications");
        var detailResponse = await client.GetAsync($"/api/v1/employee/applications/{Guid.NewGuid()}");
        var approveResponse = await client.PostAsJsonAsync(
            $"/api/v1/employee/applications/{Guid.NewGuid()}/approve",
            new ApproveApplicationRequest(10_000m, 12, 12m));
        var rejectResponse = await client.PostAsJsonAsync(
            $"/api/v1/employee/applications/{Guid.NewGuid()}/reject",
            new RejectApplicationRequest("Недоступно клиенту."));
        var statisticsResponse = await client.GetAsync("/api/v1/employee/statistics");
        var schedulePdfResponse = await client.GetAsync($"/api/v1/applications/{Guid.NewGuid()}/schedule/pdf");
        var scheduleExcelResponse = await client.GetAsync($"/api/v1/applications/{Guid.NewGuid()}/schedule/excel");

        listResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        detailResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        approveResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        rejectResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        statisticsResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        schedulePdfResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        scheduleExcelResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<TestApplication> CreateUnderReviewApplicationAsync(HttpClient client)
    {
        var profileResponse = await client.PutAsJsonAsync("/api/v1/profile", ValidProfile with
        {
            MonthlyIncome = 3000m,
            ExistingMonthlyPayments = 0m,
            Dependents = 0
        });
        profileResponse.EnsureSuccessStatusCode();
        var product = await GetConsumerProductAsync(client);
        var response = await client.PostAsJsonAsync(
            "/api/v1/applications",
            new CreateApplicationRequest(product.Id, 45_000m, 60));
        response.EnsureSuccessStatusCode();
        var application = (await response.ReadAsAsync<TestApplication>())!;
        application.Status.Should().Be("UnderReview");
        return application;
    }

    private async Task<HttpClient> CreateClientWithProfileAsync(string? email = null)
    {
        var client = _factory.CreateClient();
        client.Authorize(await client.RegisterConfirmedClientAsync(_factory, email ?? ApiClientExtensions.UniqueEmail()));

        var profileResponse = await client.PutAsJsonAsync("/api/v1/profile", ValidProfile);
        profileResponse.EnsureSuccessStatusCode();

        return client;
    }

    private async Task<HttpClient> CreateEmployeeClientAsync()
    {
        var client = _factory.CreateClient();
        client.Authorize(await client.LoginAndReadTokensAsync(ApiFactory.SeededEmployeeEmail, ApiFactory.SeededEmployeePassword));
        return client;
    }

    private static async Task<CreditProductResponse> GetConsumerProductAsync(HttpClient client)
    {
        var products = await (await client.GetAsync("/api/v1/products")).ReadAsAsync<List<CreditProductResponse>>();
        return products!.First(product => product.Name == "Потребительский «На любые цели»");
    }

    private static async Task<HttpResponseMessage> PostWithIdempotencyKeyAsync(HttpClient client, CreateApplicationRequest request, string key)
    {
        var content = JsonContent.Create(request, options: ApiClientExtensions.JsonOptions);
        content.Headers.Add("Idempotency-Key", key);
        return await client.PostAsync("/api/v1/applications", content);
    }

    private sealed record TestApplication(
        Guid Id,
        Guid CreditProductId,
        string ProductName,
        decimal Amount,
        int TermMonths,
        decimal InterestRate,
        string Status,
        int? Score,
        decimal? IncomeAtApply,
        decimal? ExistingPaymentsAtApply,
        int? AgeAtApply,
        List<TestStatusHistoryEntry> StatusHistory,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);

    private sealed record TestStatusHistoryEntry(string? FromStatus, string ToStatus, string? Comment);

    private sealed record TestPagedEmployeeApplication(
        int Page,
        int PageSize,
        int TotalCount,
        List<TestEmployeeApplicationListItem> Items);

    private sealed record TestEmployeeApplicationListItem(
        Guid Id,
        decimal Amount,
        string Status,
        int? Score,
        DateTimeOffset CreatedAt);

    private sealed record TestEmployeeApplicationDetails(
        TestApplication Application,
        List<TestEmployeeScoringResult> ScoringResults,
        TestProposedPaymentSchedule ProposedSchedule);

    private sealed record TestEmployeeScoringResult(string RuleCode, string RuleName, bool Passed, int Points, string Details);

    private sealed record TestProposedPaymentSchedule(DateOnly FirstPaymentDate, TestPaymentSchedule Schedule);

    private sealed record TestPaymentSchedule(List<TestPaymentScheduleItem> Payments, decimal TotalPaid, decimal Overpayment);

    private sealed record TestPaymentScheduleItem(
        int Number,
        DateOnly Date,
        decimal Payment,
        decimal InterestPart,
        decimal PrincipalPart,
        decimal RemainingBalance);

    private sealed record TestApplicationSchedule(DateOnly FirstPaymentDate, TestPaymentSchedule Schedule);

    private sealed record TestEmployeeStatistics(
        DateTimeOffset PeriodFrom,
        DateTimeOffset PeriodTo,
        int TotalApplications,
        int ApprovedApplications,
        decimal? ApprovalRate,
        decimal? AverageAmount,
        decimal? AverageTermMonths);

    private sealed record TestPagedApplication(
        int Page,
        int PageSize,
        int TotalCount,
        List<TestApplication> Items);
}
