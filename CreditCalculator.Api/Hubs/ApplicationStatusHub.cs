using CreditCalculator.Api.Authentication;
using CreditCalculator.Application.Abstractions;
using CreditCalculator.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CreditCalculator.Api.Hubs;

[Authorize]
public sealed class ApplicationStatusHub : Hub
{
    private readonly IAppDbContext _dbContext;

    public ApplicationStatusHub(IAppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task SubscribeToApplication(Guid applicationId)
    {
        var user = Context.User ?? throw new HubException("Не удалось определить пользователя.");
        var userId = user.GetUserId();

        // Сотрудник видит все заявки, клиент — только свои. Без проверки любой аутентифицированный
        // пользователь мог бы подписаться на чужие уведомления по ID заявки.
        var allowed = user.IsInRole(nameof(Role.Employee))
            || await _dbContext.Applications
                .AsNoTracking()
                .AnyAsync(application => application.Id == applicationId && application.UserId == userId);

        if (!allowed)
            throw new HubException("Нет доступа к заявке.");

        await Groups.AddToGroupAsync(Context.ConnectionId, $"application:{applicationId}");
    }

    public async Task UnsubscribeFromApplication(Guid applicationId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"application:{applicationId}");
    }
}