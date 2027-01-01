using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Infrastructure.Identity.CurrentUser;

public sealed class BackgroundActor : IBackgroundActor
{
    public ICurrentUser? User { get; private set; }

    public void ActAs(BackgroundActorUser user) => User = user;
}
