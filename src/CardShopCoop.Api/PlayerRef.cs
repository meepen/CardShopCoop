using System;

namespace CardShopCoop.Api
{
    /// <summary>
    /// A player in the session, for messages that name someone other than their sender.
    /// <see cref="Name"/>, <see cref="IsHost"/> and <see cref="IsSelf"/> are the public identity
    /// and <see cref="State"/> is that player's live in-game state; the underlying id is internal
    /// wire identity and must not be used by an integrating mod. For every player known to the
    /// session, the framework reuses one canonical instance for the whole session, so a roster
    /// reference, <c>peer.Player</c> and a reference decoded from a DTO are the same object.
    /// References from a previous session never match players in a later session.
    /// A <see cref="PlayerRef"/> in a DTO is a reference supplied by the sender, not an
    /// authentication token; use <see cref="CoopMessageContext.Peer"/> for the authenticated
    /// sender of an inbound message.
    /// </summary>
    public sealed class PlayerRef : IEquatable<PlayerRef>
    {
        internal PlayerRef(int id, int sessionGeneration, string name, bool isHost, bool isSelf)
        {
            Id = id;
            SessionGeneration = sessionGeneration;
            Name = name;
            IsHost = isHost;
            IsSelf = isSelf;
        }

        /// <summary>Host-canonical wire identity: 0 is the host, 1..N are clients. Internal to
        /// the framework; compare <see cref="PlayerRef"/> objects instead.</summary>
        internal int Id
        {
            get;
        }

        /// <summary>Session generation in which this reference was created, so a reference kept
        /// past a session end never aliases a different player assigned the same id in a later
        /// session.</summary>
        internal int SessionGeneration
        {
            get;
        }

        /// <summary>The roster display name, or null before the roster has supplied one.</summary>
        public string Name
        {
            get; private set;
        }

        public bool IsHost
        {
            get; private set;
        }

        public bool IsSelf
        {
            get; private set;
        }

        /// <summary>
        /// The player's live in-game state, or null outside a session, before the first state
        /// sample for this player, or after the player leaves. The returned instance is stable for
        /// the session and is updated in place; read it directly rather than taking a snapshot of
        /// its values. A cached instance reports <see cref="PlayerState.IsAvailable"/> false when
        /// it stops being current.
        /// </summary>
        public PlayerState State => CoopApi.Context?.GetPlayerState(this);

        /// <summary>
        /// Refreshes the roster data on the one canonical instance for a player. A name decoded
        /// from a message is only a fallback until the authoritative roster supplies one.
        /// </summary>
        internal void Update(string name, bool isHost, bool isSelf, bool trustedName)
        {
            if (!string.IsNullOrEmpty(name) && (trustedName || string.IsNullOrEmpty(Name)))
            {
                Name = name;
            }

            IsHost = isHost;
            IsSelf = isSelf;
        }

        public bool Equals(PlayerRef other)
            => other != null && Id == other.Id && SessionGeneration == other.SessionGeneration;

        public override bool Equals(object obj) => Equals(obj as PlayerRef);

        public override int GetHashCode() => unchecked((Id * 397) ^ SessionGeneration);

        public static bool operator ==(PlayerRef left, PlayerRef right) => Equals(left, right);

        public static bool operator !=(PlayerRef left, PlayerRef right) => !Equals(left, right);

        public override string ToString() => Name
            ?? (IsHost ? "Host" : "Player");
    }
}
