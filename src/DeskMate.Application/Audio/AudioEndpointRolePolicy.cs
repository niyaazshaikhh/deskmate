namespace DeskMate.Application.Audio;

public enum AudioEndpointRole
{
    Multimedia,
    Console,
    Communications
}

public static class AudioEndpointRolePolicy
{
    public static ReadOnlySpan<AudioEndpointRole> GetPriority(bool voiceCallMode) => voiceCallMode
        ? [AudioEndpointRole.Communications, AudioEndpointRole.Multimedia, AudioEndpointRole.Console]
        : [AudioEndpointRole.Multimedia, AudioEndpointRole.Console, AudioEndpointRole.Communications];

    public static bool RequiresRebind(string? currentEndpointId, string? resolvedEndpointId) =>
        !string.Equals(currentEndpointId, resolvedEndpointId, StringComparison.OrdinalIgnoreCase);
}
