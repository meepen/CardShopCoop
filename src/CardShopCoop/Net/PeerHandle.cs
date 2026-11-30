using System;
using CardShopCoop.Api;
using CardShopCoop.Modules.Presence;
using CardShopCoop.Net.Connection;

namespace CardShopCoop.Net
{
    /// <summary>
    /// The core implementation of the public <see cref="ICoopPeer"/>. It is the only bridge
    /// between a public peer handle and a transport connection: a module can address a peer but
    /// can never reach the connection id or the socket itself.
    /// </summary>
    internal sealed class PeerHandle : ICoopPeer
    {
        private static PeerHandle _cachedSelf;
        private static CoopRole _cachedSelfRole;
        private static int _cachedSelfId = int.MinValue;
        private static int _cachedSelfGeneration = -1;

        private static PeerHandle _cachedClientHostPlaceholder;
        private static int _cachedClientHostGeneration = -1;

        private readonly PeerConnection _connection;
        private readonly int _canonicalId;
        private readonly int _sessionGeneration;
        private readonly bool _isHost;
        private readonly bool _isSelf;

        private PeerHandle(PeerConnection connection, int canonicalId, int sessionGeneration,
            bool isHost, bool isSelf)
        {
            _connection = connection;
            _canonicalId = canonicalId;
            _sessionGeneration = sessionGeneration;
            _isHost = isHost;
            _isSelf = isSelf;
        }

        internal PeerConnection Connection => _connection;

        internal int CanonicalId => _canonicalId;

        public string Name => ResolveName(_connection, _canonicalId, IsHost, IsSelf);

        public ConnectionState State
        {
            get
            {
                if (_connection != null)
                {
                    return _connection.State;
                }

                if (_isSelf)
                {
                    if (CoopCore.Role == CoopRole.Host)
                    {
                        return ConnectionState.FullyJoined;
                    }

                    if (CoopCore.Role == CoopRole.Client)
                    {
                        return FindConnection(1)?.State ?? ConnectionState.Connected;
                    }

                    return ConnectionState.Disconnected;
                }

                return _isHost && CoopCore.Role == CoopRole.Client
                    ? FindConnection(1)?.State ?? ConnectionState.Connected
                    : ConnectionState.Disconnected;
            }
        }

        public bool IsHost => _connection != null ? _connection.IsHost : _isHost;

        public bool IsSelf => _connection != null ? _connection.IsSelf : _isSelf;

        public PlayerRef Player
        {
            get
            {
                if (_canonicalId < 0 || CoopCore.Role == CoopRole.None
                    || !CoopCore.IsSessionGeneration(_sessionGeneration))
                {
                    return null;
                }

                return _connection?.Player
                    ?? PresenceApi.ResolvePlayerRef(_canonicalId)
                    ?? PresenceApi.GetOrCreatePlayerRef(_canonicalId, Name);
            }
        }

        public void Send(INetMessage message)
        {
            var core = CoopCore.Instance ?? throw new InvalidOperationException(
                "Cannot send to a co-op peer because the co-op core is not running.");
            core.SendMessage(this, message);
        }

        /// <summary>Clears cached local handles when a session ends.</summary>
        internal static void ClearCaches()
        {
            _cachedSelf = null;
            _cachedSelfRole = CoopRole.None;
            _cachedSelfId = int.MinValue;
            _cachedSelfGeneration = -1;
            _cachedClientHostPlaceholder = null;
            _cachedClientHostGeneration = -1;
        }

        /// <summary>
        /// Fills a live connection's <see cref="ICoopPeer"/> identity from the session roster,
        /// so a lifecycle callback typed <see cref="PeerConnection"/>, the same callback typed
        /// <see cref="ICoopPeer"/>, and <see cref="ICoopContext.Peers"/> all report the same
        /// player, host flag, and self flag. Returns the connection for call chaining.
        /// </summary>
        internal static PeerConnection BindIdentity(PeerConnection connection)
        {
            if (connection == null)
            {
                return null;
            }

            var canonicalId = CanonicalIdFor(connection);
            var isHost = CoopCore.Role == CoopRole.Client && connection.Id == 1;
            var isSelf = CoopCore.Role == CoopRole.Client
                && CoopCore.LocalConnectionId >= 0
                && connection.Id == CoopCore.LocalConnectionId;
            connection.IsHost = isHost;
            connection.IsSelf = isSelf;
            connection.Player = PresenceApi.ResolvePlayerRef(canonicalId)
                ?? PresenceApi.GetOrCreatePlayerRef(canonicalId,
                    ResolveName(connection, canonicalId, isHost, isSelf));
            // One send path for every way of addressing a peer: the connection object hands the
            // message to the same CoopCore.SendMessage the peer handle uses.
            connection.SendOverride ??= message =>
            {
                var core = CoopCore.Instance ?? throw new InvalidOperationException(
                    "Cannot send to a co-op peer because the co-op core is not running.");
                core.SendMessage(connection, message);
            };
            if (connection.CachedHandle is not PeerHandle existing
                || existing._canonicalId != canonicalId
                || existing._isHost != isHost
                || existing._isSelf != isSelf
                || !CoopCore.IsSessionGeneration(existing._sessionGeneration))
            {
                connection.CachedHandle = new PeerHandle(connection, canonicalId,
                    CoopCore.SessionGeneration, isHost, isSelf);
            }

            return connection;
        }

        private static int CanonicalIdFor(PeerConnection connection)
            => PresenceApi.CanonicalIdForConnection(connection.Id);

        private static string ResolveName(PeerConnection connection, int canonicalId, bool isHost,
            bool isSelf)
        {
            if (isSelf)
            {
                return PresenceApi.LocalPlayerName;
            }

            var name = PresenceApi.PeerNameForCanonical(canonicalId);
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }

            if (!string.IsNullOrEmpty(connection?.Name))
            {
                return connection.Name;
            }

            return isHost ? "Host" : "Player " + canonicalId;
        }

        /// <summary>Wraps a live transport connection. On a client the host link is connection 1
        /// locally but player 0 canonically. Returns the cached handle for that connection once
        /// bound so per-message and per-frame reads do not allocate or re-query the roster.</summary>
        internal static PeerHandle ForConnection(PeerConnection connection)
        {
            if (connection == null)
            {
                return null;
            }

            if (connection.CachedHandle is PeerHandle cached
                && CoopCore.IsSessionGeneration(cached._sessionGeneration))
            {
                return cached;
            }

            BindIdentity(connection);
            return connection.CachedHandle as PeerHandle;
        }

        /// <summary>This machine's player handle, or null outside a session. The host has no
        /// connection object for itself; a client's own player id is the one the host assigned
        /// at join.</summary>
        internal static PeerHandle Self()
        {
            var role = CoopCore.Role;
            if (role == CoopRole.None)
            {
                return null;
            }

            var generation = CoopCore.SessionGeneration;
            var id = role == CoopRole.Host ? 0 : CoopCore.LocalConnectionId;
            if (_cachedSelf != null
                && _cachedSelfRole == role
                && _cachedSelfId == id
                && _cachedSelfGeneration == generation)
            {
                return _cachedSelf;
            }

            // Do not fall back to canonical 0 on a client: that is the host, and a client that has
            // not received Welcome.SelfId yet must not report the host as itself. Player stays null
            // until the transport assigns the real canonical id.
            _cachedSelf = new PeerHandle(null, id, generation, role == CoopRole.Host, true);
            _cachedSelfRole = role;
            _cachedSelfId = id;
            _cachedSelfGeneration = generation;
            return _cachedSelf;
        }

        /// <summary>The host's player handle: self on the host, the connection-1 peer on a
        /// client, or null outside a session.</summary>
        internal static PeerHandle Host()
        {
            var role = CoopCore.Role;
            if (role == CoopRole.None)
            {
                return null;
            }

            if (role == CoopRole.Host)
            {
                return Self();
            }

            var live = ForConnection(FindConnection(1));
            if (live != null)
            {
                return live;
            }

            var generation = CoopCore.SessionGeneration;
            if (_cachedClientHostPlaceholder == null
                || _cachedClientHostGeneration != generation)
            {
                _cachedClientHostPlaceholder = new PeerHandle(null, 0, generation, true, false);
                _cachedClientHostGeneration = generation;
            }

            return _cachedClientHostPlaceholder;
        }

        private static PeerConnection FindConnection(int id)
        {
            var connections = CoopCore.Instance?.Net?.Connections;
            if (connections == null)
            {
                return null;
            }

            for (var i = 0; i < connections.Count; i++)
            {
                var connection = connections[i];
                if (connection != null && connection.Id == id)
                {
                    return connection;
                }
            }

            return null;
        }

        public override bool Equals(object obj)
        {
            if (obj is PeerHandle other)
            {
                return other._canonicalId == _canonicalId
                    && other._sessionGeneration == _sessionGeneration
                    && other._isSelf == _isSelf
                    && other._isHost == _isHost;
            }

            if (obj is PeerConnection connection)
            {
                return ReferenceEquals(_connection, connection)
                    || (connection.CachedHandle is PeerHandle handle && Equals(handle));
            }

            return false;
        }

        public override int GetHashCode()
            => unchecked((_canonicalId * 397) ^ _sessionGeneration);

        public override string ToString() => Name;
    }
}
