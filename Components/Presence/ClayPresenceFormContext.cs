namespace Clayzor.Lib.Web.Controls.Components.Presence;

/// <summary>Передаёт состояние присутствия от карточки к общему toolbar без привязки к странице.</summary>
internal sealed class ClayPresenceFormContext
{
    internal ClayPresenceTarget? Target { get; private set; }
    internal IReadOnlyList<ClayPresenceAccess>? Participants { get; private set; }
    internal event Action? Changed;

    internal void SetTarget(ClayPresenceTarget? target)
    {
        Target = target;
        Participants = null;
        Changed?.Invoke();
    }

    internal void SetParticipants(IReadOnlyList<ClayPresenceAccess>? participants)
    {
        Participants = participants;
        Changed?.Invoke();
    }

    internal void Clear(ClayPresenceTarget? target)
    {
        if (Target == target)
            SetTarget(null);
    }
}
