using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using UnityEngine;

namespace CardShopCoop.Api
{
    /// <summary>What a session player is currently holding.</summary>
    public enum PlayerHoldState : byte
    {
        None = 0,
        Box = 1,
        Items = 2,
        Cards = 3,
        CardAlbum = 4,
    }

    /// <summary>
    /// The live in-game state of one session player. A <see cref="PlayerRef"/> exposes exactly one
    /// stable instance through <see cref="PlayerRef.State"/>; that instance is updated in place
    /// as new presence samples arrive, so read its properties directly instead of caching them.
    /// All members are read-only to an integrating mod and are only valid on the Unity main
    /// thread.
    /// </summary>
    public sealed class PlayerState
    {
        private static readonly IReadOnlyList<EItemType> NoItems =
            Array.AsReadOnly(Array.Empty<EItemType>());
        private static readonly IReadOnlyList<CardData> NoCards =
            Array.AsReadOnly(Array.Empty<CardData>());
        private const int BoxIsBigIndex = 0;
        private const int BoxProductIndex = 1;

        internal PlayerState(int playerId, bool isLocal)
        {
            PlayerId = playerId;
            IsLocal = isLocal;
        }

        internal int PlayerId
        {
            get;
        }

        internal bool IsLocal
        {
            get;
        }

        internal bool HasState
        {
            get; set;
        }

        internal bool HasHold
        {
            get; set;
        }

        internal bool HasModel
        {
            get; set;
        }

        internal byte HoldByte
        {
            get; set;
        }

        internal long Receipt
        {
            get; set;
        }

        internal int[] RawHoldTypes
        {
            get; set;
        }

        internal CardData[] RawHoldCards
        {
            get; set;
        }

        /// <summary>
        /// True while this state is filled by a current session sample. A captured
        /// <see cref="PlayerState"/> turns false when its player leaves or the session ends.
        /// </summary>
        public bool IsAvailable => HasState;

        /// <summary>Where the player's body is. This is the walker transform, not the camera.</summary>
        public Vector3 Position
        {
            get; internal set;
        }

        /// <summary>The player's horizontal facing angle in degrees.</summary>
        public float Yaw
        {
            get; internal set;
        }

        /// <summary>Where the player's camera is, as last sampled by the sender.</summary>
        public Vector3 CameraPosition
        {
            get; internal set;
        }

        /// <summary>The player's camera rotation, as last sampled by the sender.</summary>
        public Quaternion CameraRotation
        {
            get; internal set;
        }

        /// <summary>Horizontal movement speed in units per second, as reported by the sender.</summary>
        public float Speed
        {
            get; internal set;
        }

        /// <summary>True while the player is crouched.</summary>
        public bool Crouching
        {
            get; internal set;
        }

        /// <summary>The player's current hold pose.</summary>
        public PlayerHoldState Hold
        {
            get; internal set;
        }

        /// <summary>True when the player is carrying a box and that box is the large size.</summary>
        public bool IsHoldingBigBox
        {
            get; internal set;
        }

        /// <summary>
        /// Item types in the player's hold. For an item packaging box this contains its product
        /// type (<see cref="EItemType.None"/> when the box is empty or its product is unavailable
        /// on this build); for a furniture box it is empty; for hand-held items it contains every
        /// carried item type; otherwise it is empty.
        /// </summary>
        public IReadOnlyList<EItemType> HeldItemTypes
        {
            get; internal set;
        } = NoItems;

        /// <summary>
        /// Cards currently fanned in the player's hand. The list is never null and contains no
        /// null entries; treat the card objects as read-only snapshots (do not mutate them in
        /// place).
        /// </summary>
        public IReadOnlyList<CardData> HeldCards
        {
            get; internal set;
        } = NoCards;

        /// <summary>True when the player's appearance is female.</summary>
        public bool IsFemale
        {
            get; internal set;
        }

        /// <summary>The player's selected body model index.</summary>
        public int ModelIndex
        {
            get; internal set;
        }

        /// <summary>
        /// Time since this player's most recent presence sample arrived. Zero for the local player
        /// and while <see cref="IsAvailable"/> is false.
        /// </summary>
        public TimeSpan Age
        {
            get
            {
                if (IsLocal || !HasState || Receipt == 0)
                {
                    return TimeSpan.Zero;
                }

                var elapsed = Stopwatch.GetTimestamp() - Receipt;
                return elapsed <= 0
                    ? TimeSpan.Zero
                    : TimeSpan.FromSeconds((double)elapsed / Stopwatch.Frequency);
            }
        }

        internal void SetLocalState(Vector3 position, float yaw, Vector3 cameraPosition,
            Quaternion cameraRotation, float speed, bool crouching)
        {
            Position = position;
            Yaw = yaw;
            CameraPosition = cameraPosition;
            CameraRotation = cameraRotation;
            Speed = speed;
            Crouching = crouching;
            Receipt = 0;
            HasState = true;
        }

        internal void SetRemoteState(Vector3 position, float yaw, Vector3 cameraPosition,
            Quaternion cameraRotation, float speed, bool crouching)
        {
            Position = position;
            Yaw = yaw;
            CameraPosition = cameraPosition;
            CameraRotation = cameraRotation;
            Speed = speed;
            Crouching = crouching;
            Receipt = Stopwatch.GetTimestamp();
            HasState = true;
        }

        internal void SetHold(byte hold, IReadOnlyList<int> holdTypes,
            IReadOnlyList<CardData> holdCards)
        {
            var holdState = ToHoldState(hold);
            HoldByte = hold;
            Hold = holdState;

            if (holdState is PlayerHoldState.Box or PlayerHoldState.Items
                && holdTypes != null && holdTypes.Count > 0)
            {
                RawHoldTypes = CopyInts(holdTypes);
            }
            else
            {
                RawHoldTypes = null;
            }

            IsHoldingBigBox = holdState == PlayerHoldState.Box && RawHoldTypes != null
                && RawHoldTypes.Length > BoxIsBigIndex && RawHoldTypes[BoxIsBigIndex] != 0;

            var heldItems = BuildHeldItemTypes(holdState, RawHoldTypes);
            HeldItemTypes = heldItems.Length == 0 ? NoItems : Array.AsReadOnly(heldItems);

            if (holdState == PlayerHoldState.Cards && holdCards != null && holdCards.Count > 0)
            {
                var rawCards = CopyNonNullCards(holdCards);
                RawHoldCards = rawCards.Length == 0 ? null : rawCards;
                // Keep a separate public snapshot array so a caller mutating CardData in place
                // cannot corrupt the internal RawHoldCards used for change detection and baselines.
                HeldCards = rawCards.Length == 0 ? NoCards : Array.AsReadOnly(CopyNonNullCards(rawCards));
            }
            else
            {
                RawHoldCards = null;
                HeldCards = NoCards;
            }

            HasHold = true;
        }

        internal void SetModel(bool female, int modelIndex)
        {
            IsFemale = female;
            ModelIndex = modelIndex;
            HasModel = true;
        }

        internal void ClearModel()
        {
            IsFemale = false;
            ModelIndex = 0;
            HasModel = false;
        }

        internal void MarkUnavailable()
        {
            HasState = false;
            Receipt = 0;
            Position = default(Vector3);
            Yaw = 0f;
            CameraPosition = default(Vector3);
            CameraRotation = Quaternion.identity;
            Speed = 0f;
            Crouching = false;
            ClearHold();
            ClearModel();
        }

        private void ClearHold()
        {
            HasHold = false;
            HoldByte = 0;
            Hold = PlayerHoldState.None;
            IsHoldingBigBox = false;
            RawHoldTypes = null;
            RawHoldCards = null;
            HeldItemTypes = NoItems;
            HeldCards = NoCards;
        }

        private static PlayerHoldState ToHoldState(byte hold)
        {
            switch (hold)
            {
                case (byte)PlayerHoldState.Box:
                    return PlayerHoldState.Box;
                case (byte)PlayerHoldState.Items:
                    return PlayerHoldState.Items;
                case (byte)PlayerHoldState.Cards:
                    return PlayerHoldState.Cards;
                case (byte)PlayerHoldState.CardAlbum:
                    return PlayerHoldState.CardAlbum;
                default:
                    return PlayerHoldState.None;
            }
        }

        private static EItemType[] BuildHeldItemTypes(PlayerHoldState hold, int[] holdTypes)
        {
            if (holdTypes == null || holdTypes.Length == 0)
            {
                return Array.Empty<EItemType>();
            }

            if (hold == PlayerHoldState.Box)
            {
                // A box hold packs [isBigBox, productType] into the wire list. The flag is not
                // an item id, so the public view is just the product type.
                return holdTypes.Length > BoxProductIndex
                    ? new[] { (EItemType)holdTypes[BoxProductIndex] }
                    : Array.Empty<EItemType>();
            }

            if (hold != PlayerHoldState.Items)
            {
                return Array.Empty<EItemType>();
            }

            var items = new EItemType[holdTypes.Length];
            for (var i = 0; i < items.Length; i++)
            {
                items[i] = (EItemType)holdTypes[i];
            }

            return items;
        }

        private static int[] CopyInts(IReadOnlyList<int> values)
        {
            var copy = new int[values.Count];
            for (var i = 0; i < copy.Length; i++)
            {
                copy[i] = values[i];
            }

            return copy;
        }

        private static CardData[] CopyNonNullCards(IReadOnlyList<CardData> values)
        {
            var count = 0;
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] != null)
                {
                    count++;
                }
            }

            if (count == 0)
            {
                return Array.Empty<CardData>();
            }

            var copy = new CardData[count];
            var index = 0;
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] == null)
                {
                    continue;
                }

                var card = new CardData();
                card.CopyData(values[i]);
                copy[index++] = card;
            }

            return copy;
        }
    }
}
