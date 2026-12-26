using AuthService.Application.Interfaces;
using AuthService.Domain.Entities;
using AuthService.Infrastructure.Data;

namespace AuthService.Infrastructure.Repositories;

public sealed class OutboxMessageRepository(ApplicationDbContext context) : IOutboxMessageRepository
{
    public async Task AddAsync(
        OutboxMessage message,
        CancellationToken cancellationToken = default) =>
        await context.OutboxMessages.AddAsync(message, cancellationToken);
}
