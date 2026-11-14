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
        /// Item types in the player's hold. For a box this contains the box's product type; for
        /// hand-held items it contains every carried item type; otherwise it is empty.
        /// </summary>
        public IReadOnlyList<EItemType> HeldItemTypes
        {
            get; internal set;
        } = NoItems;

        /// <summary>
        /// Cards currently fanned in the player's hand. These are snapshots: changing a value does
        /// not change the session.
        /// </summary>
        public IReadOnlyList<CardData> HeldCards
        {
            get; internal set;
        } = NoCards;

        /// <summary>The number of cards in the player's hand.</summary>
        public int HeldCardCount
        {
            get; internal set;
        }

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

        /// <summary>The player's serialized character customization, or null when unknown.</summary>
        public string CustomizationJson
        {
            get; internal set;
        }

        /// <summary>
        /// Time since this player's most recent presence sample arrived. Zero for the local player
        /// and for players whose state has not been received yet.
        /// </summary>
        public TimeSpan Age
        {
            get
            {
                if (IsLocal || Receipt == 0)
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
            RawHoldTypes = holdTypes == null ? null : CopyInts(holdTypes);
            RawHoldCards = holdCards == null ? null : CopyCards(holdCards);
            IsHoldingBigBox = holdState == PlayerHoldState.Box && holdTypes != null
                && holdTypes.Count > BoxIsBigIndex && holdTypes[BoxIsBigIndex] != 0;
            HeldItemTypes = Array.AsReadOnly(BuildHeldItemTypes(holdState, RawHoldTypes));
            HeldCards = holdState == PlayerHoldState.Cards && holdCards != null
                ? Array.AsReadOnly(CopyCards(holdCards))
                : NoCards;
            HeldCardCount = holdState == PlayerHoldState.Cards && holdCards != null
                ? holdCards.Count
                : 0;
            HasHold = true;
        }

        internal void SetModel(bool female, int modelIndex, string customizationJson)
        {
            IsFemale = female;
            ModelIndex = modelIndex;
            CustomizationJson = customizationJson;
        }

        internal void ClearModel()
        {
            IsFemale = false;
            ModelIndex = 0;
            CustomizationJson = null;
        }

        internal void MarkUnavailable()
        {
            HasState = false;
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
            HeldCardCount = 0;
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

        private static CardData[] CopyCards(IReadOnlyList<CardData> values)
        {
            var copy = new CardData[values.Count];
            for (var i = 0; i < copy.Length; i++)
            {
                if (values[i] == null)
                {
                    continue;
                }

                copy[i] = new CardData();
                copy[i].CopyData(values[i]);
            }

            return copy;
        }
    }
}
