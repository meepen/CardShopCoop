namespace CardShopCoop.Modules.Presence
{
    /// <summary>
    /// Central mapping from a host-canonical player id to the avatar id the renderer uses for
    /// that player. On the host, a remote client keeps its connection-space id; on a client, the
    /// host is avatar 1 and every other client is 1000 + its host-canonical id.
    /// </summary>
    internal static class PresenceAvatarIds
    {
        internal const int HostOnClient = 1;
        private const int RemotePeerBase = 1000;

        internal static int ForPlayer(int canonicalPlayerId)
        {
            if (canonicalPlayerId < 0)
            {
                return 0;
            }

            if (CoopCore.Role == CoopRole.Host)
            {
                return canonicalPlayerId;
            }

            return canonicalPlayerId == 0
                ? HostOnClient
                : RemotePeerBase + canonicalPlayerId;
        }
    }
}
