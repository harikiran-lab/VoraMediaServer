using Microsoft.Extensions.Logging;
using Vora.Application.Actors.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Actors;

namespace Vora.Application.Actors;

public interface IActorManager
{
    Task<ActorVM?> GetActorProfileAsync(Guid id, MediaAccessFilter access);
    Task<Guid> CreateCustomActorAsync(string name, string? profileImageUrl);
}

public class ActorManager(IActorRepository repository, IMediaAccessGuard accessGuard, ILogger<ActorManager> logger) : IActorManager
{
    public async Task<ActorVM?> GetActorProfileAsync(Guid id, MediaAccessFilter access)
    {
        var actor = await repository.GetProjectedByIdAsync(id, ActorVM.Projection);
        if (actor == null || !access.IsRestricted()) return actor;
        var openable = await accessGuard.OpenableAsync(actor.Filmography.Select(r => r.Id), access);
        actor.Filmography = actor.Filmography.Where(r => openable.Contains(r.Id)).ToList();
        return actor;
    }

    public async Task<Guid> CreateCustomActorAsync(string name, string? profileImageUrl)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Actor name is required.", nameof(name));
        }

        try
        {
            var existing = await repository.GetActorByNameAsync(name);
            if (existing != null)
            {
                return existing.Id;
            }

            var newActor = new Actor
            {
                Name = name,
                ProfileImageUrl = profileImageUrl,
                IsCustom = true
            };

            await repository.AddActorAsync(newActor);
            return newActor.Id;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to create custom actor {ActorName}", name);
            throw;
        }
    }
}
