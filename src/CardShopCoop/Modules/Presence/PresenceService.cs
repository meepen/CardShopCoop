using System;
using System.Collections.Generic;
using CardShopCoop.Runtime;
using HarmonyLib;
using UnityEngine;
using CardShopCoop.Api;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>All game-facing state owned by the presence module. Network behaviours only
    /// provide authority and transport; this service keeps model editing and rendering usable
    /// by UI code without exposing either behaviour's internals.</summary>
    internal sealed class PresenceService
    {
        private const int ModelHistoryLimit = 30;
        private static readonly AccessTools.FieldRef<InteractionPlayerController, List<Item>> HoldItemsRef =
            TryCreateFieldRef<InteractionPlayerController, List<Item>>("m_HoldItemList");
        private static readonly AccessTools.FieldRef<InteractionPlayerController, List<InteractableCard3d>> HoldCardsRef =
            TryCreateFieldRef<InteractionPlayerController, List<InteractableCard3d>>("m_CurrentHoldingCard3dList");
        private static readonly AccessTools.FieldRef<InteractionPlayerController, bool> ViewAlbumRef =
            TryCreateFieldRef<InteractionPlayerController, bool>("m_IsViewCardAlbumMode");
        private static readonly AccessTools.FieldRef<InteractionPlayerController, Item> ActiveSprayRef =
            TryCreateFieldRef<InteractionPlayerController, Item>("m_CurrentHoldSprayItem");
        private static readonly AccessTools.FieldRef<InteractionPlayerController, InteractablePackagingBox> HoldingBoxRef =
            TryCreateFieldRef<InteractionPlayerController, InteractablePackagingBox>("m_CurrentHoldingBox");
        private static readonly AccessTools.FieldRef<InteractionPlayerController, InteractablePackagingBox_Item> HoldingItemBoxRef =
            TryCreateFieldRef<InteractionPlayerController, InteractablePackagingBox_Item>("m_CurrentHoldingItemBox");

        private readonly CoopRuntimeContext _context;
        private readonly PresenceStateMessage _localState = new();
        private readonly List<int> _holdTypes = new();
        private readonly List<CardData> _holdCards = new();
        private readonly List<int> _lastHoldTypes = new();
        private readonly List<CardData> _lastHoldCards = new();
        private int _lastHoldKind = -1;
        private int _lastHoldComputedFrame = -1;
        private byte _lastComputedHoldKind;
        private readonly List<PresenceModelEntry> _undo = new();
        private readonly List<PresenceModelEntry> _redo = new();
        private readonly PresenceAvatarRenderer _renderer = new();
        private PresenceModelEntry _localModel;
        private PresenceModelEntry _lastCommittedModel;
        private bool _localModelReady;
        private bool _autoRepair;
        private Transform _appliedModelRoot;
        private bool _savePending;
        private float _saveIn;
        private bool _previewVisible;
        private InteractionPlayerController _ipc;
        private Transform _playerTransform;
        private Transform _cameraTransform;
        private Vector3 _lastStatePosition;
        private bool _hasLastStatePosition;
        private float _lastStateTime;
        private bool _lastCrouchLogged;
        private bool _hasCrouchLogged;
        private bool _shutdown;
        private int _modelGeneration;
        // One stable public state object per host-canonical player id. It is updated in place from
        // the same samples that drive rendering and the join baseline.
        private readonly Dictionary<int, PlayerState> _playerStates = new();

        internal static PresenceService Active
        {
            get; private set;
        }

        internal PresenceService(CoopRuntimeContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            Active = this;
            // Bridge the renderer's avatar-spawn notification to the narrow PresenceApi event so
            // features riding an avatar skeleton (a carried box) can re-resolve their anchor.
            _renderer.RemoteAvatarsChanged = PresenceApi.NotifyRemoteAvatarsChanged;
            // Appearance changes originate in the editor, a preset, undo, and the censor path.
            // Keep the public state in step without duplicating those call sites.
            ModelChanged += OnModelChangedForState;
        }

        internal Action<PresenceModelEntry> ModelChanged;
        internal int ModelGeneration => _modelGeneration;
        internal int EditorGeneration => _renderer.EditorGeneration;

        internal void Tick(float deltaTime)
        {
            if (_shutdown)
            {
                return;
            }

            if (_context.InGame())
            {
                ResolvePlayer();
                UpdateLocalPlayerState();
                RefreshLocalPlayerHold();
                if (_context.PreloadHold?.Invoke() != true)
                {
                    PresenceAvatarRenderer.ViewCamera = _cameraTransform;
                    _renderer.Tick(deltaTime);
                    _renderer.UpdatePreview(_previewVisible ? EnsureLocalModel() : null,
                        _playerTransform, _cameraTransform, _previewVisible);
                }
                else
                {
                    _renderer.DestroyPreview();
                }
            }
            else
            {
                MarkLocalPlayerStateUnavailable();
                _renderer.DestroyPreview();
            }

            FlushModelSave(deltaTime);
        }

        internal bool TryGetLocalState(out PresenceStateMessage state)
        {
            var now = Time.unscaledTime;
            if (!TryBuildLocalState(now, out state))
            {
                return false;
            }

            _lastStatePosition = state.Position;
            _lastStateTime = now;
            _hasLastStatePosition = true;
            return true;
        }

        /// <summary>
        /// Builds the local sample without advancing the send-rate speed baseline. The public
        /// state reads this every frame; only the network publisher may move the baseline.
        /// </summary>
        private bool TryBuildLocalState(float now, out PresenceStateMessage state)
        {
            ResolvePlayer();
            if (_playerTransform == null)
            {
                state = null;
                return false;
            }

            var position = _playerTransform.position;
            var camera = _cameraTransform != null ? _cameraTransform : Camera.main?.transform;
            var yaw = camera != null ? camera.eulerAngles.y : _playerTransform.eulerAngles.y;
            var cameraPosition = camera != null ? camera.position : position;
            var cameraRotation = camera != null ? camera.rotation : Quaternion.Euler(0f, yaw, 0f);
            var speed = 0f;
            if (_ipc != null && _ipc.m_WalkerCtrl != null)
            {
                var velocity = _ipc.m_WalkerCtrl.GetMovementVelocity();
                velocity.y = 0f;
                speed = Mathf.Clamp(velocity.magnitude, 0f, 6f);
            }
            else if (_hasLastStatePosition)
            {
                var elapsed = Mathf.Max(0.0001f, now - _lastStateTime);
                var delta = position - _lastStatePosition;
                delta.y = 0f;
                speed = Mathf.Clamp(delta.magnitude / elapsed, 0f, 6f);
            }

            var crouching = _ipc != null && _ipc.IsCrouching();
            if (!_hasCrouchLogged || crouching != _lastCrouchLogged)
            {
                _hasCrouchLogged = true;
                _lastCrouchLogged = crouching;
                CoopPlugin.Log.LogInfo("presence crouch local=" + crouching);
            }

            // Reuse one message: the per-frame public read and the network publish both encode
            // immediately, so no caller retains it. This keeps the per-frame state read free of
            // steady garbage.
            state = _localState;
            state.Position = position;
            state.Yaw = yaw;
            state.CameraPosition = cameraPosition;
            state.CameraRotation = cameraRotation;
            state.Speed = speed;
            // Crouch is the game's own stance flag; we only read it so the local player's
            // movement, camera and collision behavior stay entirely vanilla.
            state.Crouching = crouching;
            return IsFinite(state);
        }

        /// <summary>Forces the next <see cref="TryConsumeLocalHoldChange"/> to report a change, so
        /// a freshly joined peer receives the current hold appearance as part of its baseline.</summary>
        internal void InvalidateLocalHold()
        {
            _lastHoldKind = -1;
            _lastHoldComputedFrame = -1;
        }

        /// <summary>Returns the local hold appearance only when it differs from the last one
        /// reported. The caller sends it on the reliable lane; it never rides the 15 Hz transform
        /// stream because the verbose CardData list cannot be trusted to fit the unreliable MTU.</summary>
        internal bool TryConsumeLocalHoldChange(out PresenceHoldMessage hold)
        {
            hold = null;
            var kind = GetCurrentHoldState();
            if (!LocalHoldChanged(kind))
            {
                return false;
            }

            RememberLocalHold(kind);
            hold = new PresenceHoldMessage
            {
                Hold = kind,
                HoldTypes = kind == (byte)PlayerHoldState.Cards
                    ? null : new List<int>(_holdTypes),
                HoldCards = kind == (byte)PlayerHoldState.Cards
                    ? new List<CardData>(_holdCards) : null,
            };
            ApplyLocalHold(kind);
            return true;
        }

        private bool LocalHoldChanged(byte kind)
            => HoldChanged(kind, _holdTypes, _holdCards, _lastHoldKind, _lastHoldTypes,
                _lastHoldCards);

        private static bool HoldChanged(byte kind, IReadOnlyList<int> types,
            IReadOnlyList<CardData> cards, int lastKind, IReadOnlyList<int> lastTypes,
            IReadOnlyList<CardData> lastCards)
        {
            if (kind != lastKind)
            {
                return true;
            }

            return kind == (byte)PlayerHoldState.Cards
                ? !SameCards(cards, lastCards)
                : !SameInts(types, lastTypes);
        }

        private static bool SameInts(IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            var count = a?.Count ?? 0;
            if (count != (b?.Count ?? 0))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameCards(IReadOnlyList<CardData> a, IReadOnlyList<CardData> b)
        {
            var count = a?.Count ?? 0;
            if (count != (b?.Count ?? 0))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                if (!SameCard(a[i], b[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private void RememberLocalHold(byte kind)
        {
            _lastHoldKind = kind;
            _lastHoldTypes.Clear();
            _lastHoldTypes.AddRange(_holdTypes);
            _lastHoldCards.Clear();
            for (var i = 0; i < _holdCards.Count; i++)
            {
                var copy = new CardData();
                copy.CopyData(_holdCards[i]);
                _lastHoldCards.Add(copy);
            }
        }

        private static bool SameCard(CardData a, CardData b)
        {
            if (a == null || b == null)
            {
                return a == b;
            }

            // The game owns card identity. IsSameCardDataType covers the collectible fields;
            // isNew and gradedCardIndex are presentation fields it deliberately omits.
            return a.IsSameCardDataType(b) && a.isNew == b.isNew
                && a.gradedCardIndex == b.gradedCardIndex;
        }

        internal bool TryGetLocalPosition(out Vector3 position)
        {
            position = ResolvePlayer() != null ? _playerTransform.position : default(Vector3);
            return _playerTransform != null && IsFinite(position);
        }

        /// <summary>The stable public state for a player, or null until it has a current sample.</summary>
        internal PlayerState GetPlayerState(int playerId)
        {
            if (playerId < 0 || !_playerStates.TryGetValue(playerId, out var state)
                || !state.IsAvailable)
            {
                return null;
            }

            return state;
        }

        /// <summary>
        /// Marks a player's state unavailable without discarding the one instance for that id, so
        /// a rejoin in the same session reuses the same object instead of creating a second one.
        /// </summary>
        internal void RemovePlayerState(int playerId)
        {
            if (_playerStates.TryGetValue(playerId, out var state))
            {
                state.MarkUnavailable();
            }
        }

        internal void ClearPlayerStates()
        {
            foreach (var state in _playerStates.Values)
            {
                state.MarkUnavailable();
            }

            _playerStates.Clear();
        }

        /// <summary>Rebuilds the latest state sample for a join baseline.</summary>
        internal bool TryBuildLatestState(int playerId, out PresenceStateMessage message)
        {
            message = null;
            if (!_playerStates.TryGetValue(playerId, out var state) || !state.IsAvailable)
            {
                return false;
            }

            message = new PresenceStateMessage
            {
                Position = state.Position,
                Yaw = state.Yaw,
                CameraPosition = state.CameraPosition,
                CameraRotation = state.CameraRotation,
                Speed = state.Speed,
                Crouching = state.Crouching,
            };
            return true;
        }

        /// <summary>Rebuilds the latest hold sample for a join baseline.</summary>
        internal bool TryBuildLatestHold(int playerId, out PresenceHoldMessage message)
        {
            message = null;
            if (!_playerStates.TryGetValue(playerId, out var state) || !state.HasHold)
            {
                return false;
            }

            message = new PresenceHoldMessage
            {
                Hold = state.HoldByte,
                HoldTypes = state.RawHoldTypes == null ? null : new List<int>(state.RawHoldTypes),
                HoldCards = state.RawHoldCards == null ? null : new List<CardData>(state.RawHoldCards),
            };
            return true;
        }

        private static int LocalPlayerId => PresenceApi.LocalCanonicalId;

        private PlayerState GetOrCreatePlayerState(int playerId)
        {
            if (!_playerStates.TryGetValue(playerId, out var state))
            {
                state = new PlayerState(playerId, playerId == LocalPlayerId);
                _playerStates[playerId] = state;
            }

            return state;
        }

        private void UpdateLocalPlayerState()
        {
            var playerId = LocalPlayerId;
            if (playerId < 0)
            {
                return;
            }

            if (!TryBuildLocalState(Time.unscaledTime, out var message))
            {
                MarkLocalPlayerStateUnavailable();
                return;
            }

            var state = GetOrCreatePlayerState(playerId);
            state.SetLocalState(message.Position, message.Yaw, message.CameraPosition,
                message.CameraRotation, message.Speed, message.Crouching);
            if (!_localModelReady)
            {
                EnsureLocalModel(buildEditor: false);
            }

            if (_localModelReady && _localModel != null
                && (!state.HasModel || state.IsFemale != _localModel.Female
                    || state.ModelIndex != _localModel.ModelIndex))
            {
                state.SetModel(_localModel.Female, _localModel.ModelIndex);
            }
        }

        private void MarkLocalPlayerStateUnavailable()
        {
            var playerId = LocalPlayerId;
            if (playerId >= 0 && _playerStates.TryGetValue(playerId, out var state))
            {
                state.HasState = false;
            }
        }

        /// <summary>
        /// Keeps the public hold live even when the network publisher is paused (joining, a
        /// preload hold, or a client that cannot send yet). Change detection lives here rather
        /// than in the public API, so the state object only copies when the hold really changed.
        /// </summary>
        private void RefreshLocalPlayerHold()
        {
            if (_playerTransform == null || _ipc == null)
            {
                return;
            }

            var playerId = LocalPlayerId;
            if (playerId < 0)
            {
                return;
            }

            ApplyLocalHold(GetCurrentHoldState());
        }

        private void ApplyLocalHold(byte kind)
        {
            if (!_context.InGame())
            {
                return;
            }

            var playerId = LocalPlayerId;
            if (playerId < 0)
            {
                return;
            }

            var state = GetOrCreatePlayerState(playerId);
            if (state.HasHold && !HoldChanged(kind, _holdTypes, _holdCards, state.HoldByte,
                state.RawHoldTypes, state.RawHoldCards))
            {
                return;
            }

            state.SetHold(kind, kind == (byte)PlayerHoldState.Cards ? null : _holdTypes,
                kind == (byte)PlayerHoldState.Cards ? _holdCards : null);
        }

        private void OnModelChangedForState(PresenceModelEntry model)
            => UpdateLocalPlayerModelState(model);

        private void UpdateLocalPlayerModelState(PresenceModelEntry model)
        {
            if (model == null || !_context.InGame())
            {
                return;
            }

            var playerId = LocalPlayerId;
            if (playerId >= 0)
            {
                GetOrCreatePlayerState(playerId).SetModel(model.Female, model.ModelIndex);
            }
        }

        internal void SetName(int playerId, string name)
            => _renderer.SetName(PresenceAvatarIds.ForPlayer(playerId), name);

        internal void SetModel(int playerId, PresenceModelEntry model)
        {
            if (model == null)
            {
                return;
            }

            var avatarId = PresenceAvatarIds.ForPlayer(playerId);
            GetOrCreatePlayerState(playerId).SetModel(model.Female, model.ModelIndex);
            CoopPlugin.Log.LogInfo("appearance for avatar " + avatarId + ": "
                + (model.Female ? "female" : "male") + " " + model.ModelIndex
                + " customization=" + (model.CustomizationJson?.Length ?? 0) + " bytes");
            _renderer.SetModel(avatarId, model.Female, model.ModelIndex, model.CustomizationJson);
        }

        internal void RemoveModel(int playerId)
        {
            if (_playerStates.TryGetValue(playerId, out var state))
            {
                state.ClearModel();
            }
        }

        internal void ApplyAuthoritativeLocalModel(PresenceModelEntry model)
        {
            if (model == null)
            {
                return;
            }

            _localModel = Clone(model);
            _localModelReady = true;
            _autoRepair = false;
            _lastCommittedModel = Clone(model);
            _appliedModelRoot = null;
            CensorLocalModelIfNeeded();
            UpdateLocalPlayerModelState(_localModel);
        }

        internal void ApplyPredictionLocalModel(PresenceModelEntry model)
        {
            if (model == null)
            {
                return;
            }

            _localModel = Clone(model);
            _localModelReady = true;
            _autoRepair = false;
            _lastCommittedModel = Clone(model);
            _appliedModelRoot = null;
            CensorLocalModelIfNeeded();

            var custom = _renderer.GetEditorCustomization(_localModel.Female);
            if (custom != null)
            {
                _renderer.ApplyLocalModel(custom, _localModel);
                _appliedModelRoot = custom.transform;
            }

            QueueModelSave();
            UpdateLocalPlayerModelState(_localModel);
        }

        internal void ApplyState(int playerId, PresenceStateMessage state)
        {
            var avatarId = PresenceAvatarIds.ForPlayer(playerId);
            GetOrCreatePlayerState(playerId).SetRemoteState(state.Position, state.Yaw,
                state.CameraPosition, state.CameraRotation, state.Speed, state.Crouching);
            _renderer.UpdateState(avatarId, state.Position, state.Yaw,
                state.CameraPosition, state.CameraRotation, state.Crouching);
        }

        internal void ApplyHold(int playerId, PresenceHoldMessage hold)
        {
            var avatarId = PresenceAvatarIds.ForPlayer(playerId);
            GetOrCreatePlayerState(playerId).SetHold(hold.Hold, hold.HoldTypes, hold.HoldCards);
            _renderer.UpdateHold(avatarId, hold.Hold, hold.HoldTypes, hold.HoldCards);
        }

        /// <summary>Chest-bone anchor of the avatar holding a box, so the world module can ride the
        /// real box on the animated skeleton. <paramref name="holderConnectionId"/> is the holder's
        /// connection id as the sender saw it (0 = the host itself).</summary>
        internal bool TryGetRemoteCarryAnchor(int holderConnectionId, out Transform anchor)
        {
            anchor = null;
            var avatarId = PresenceAvatarIds.ForPlayer(holderConnectionId);
            return avatarId != 0 && _renderer.TryGetCarryAnchor(avatarId, out anchor);
        }

        internal void ShowActivity(int playerId, int pack)
        {
            var avatarId = PresenceAvatarIds.ForPlayer(playerId);
            _renderer.ShowTag(avatarId, "opening a pack!", 3f);
            _renderer.ShowPackOpen(avatarId, pack);
        }

        internal void Remove(int playerId)
            => _renderer.Remove(PresenceAvatarIds.ForPlayer(playerId));

        /// <summary>Client: the host connection is gone. Drop every remote avatar right away so
        /// nothing is left standing in the shop while the session teardown unwinds.</summary>
        internal void ClearRemoteAvatars() => _renderer.Clear();

        internal bool TryGetPeerCamera(int id, out Vector3 position, out Quaternion rotation)
            => _renderer.TryGetPlacementCamera(id, out position, out rotation);

        /// <summary>Camera pose of the peer holding something, keyed by the holder's connection id
        /// (0 = the host) so callers do not have to know the role-specific avatar id.</summary>
        internal bool TryGetPeerCameraForHolder(int holderConnectionId, out Vector3 position,
            out Quaternion rotation)
        {
            var avatarId = PresenceAvatarIds.ForPlayer(holderConnectionId);
            if (avatarId != 0)
            {
                return _renderer.TryGetPlacementCamera(avatarId, out position, out rotation);
            }

            position = default(Vector3);
            rotation = Quaternion.identity;
            return false;
        }

        /// <summary>Latest camera sample of the holder, without the avatar interpolation delay.
        /// Placement aims every game frame and relies on the game's own lerp/snap for smoothing.</summary>
        internal bool TryGetLatestPeerCameraForHolder(int holderConnectionId, out Vector3 position,
            out Quaternion rotation)
        {
            var avatarId = PresenceAvatarIds.ForPlayer(holderConnectionId);
            if (avatarId != 0)
            {
                return _renderer.TryGetPlacementCameraLatest(avatarId, out position, out rotation);
            }

            position = default(Vector3);
            rotation = Quaternion.identity;
            return false;
        }

        /// <summary><paramref name="buildEditor"/> is false for callers that only need the model
        /// payload (the host sends it to a new peer). The editor body is a full dressed clone used
        /// for the character UI and for normalizing a model; applying the payload to it on a join
        /// would build that clone even when nobody opened the tab.</summary>
        internal PresenceModelEntry EnsureLocalModel(bool buildEditor = true)
        {
            if (!_localModelReady)
            {
                var loaded = PresenceModelStore.TryLoad(out _localModel);
                _localModelReady = true;
                if (!loaded)
                {
                    ResolvePlayer();
                    _localModel = _playerTransform != null
                        ? _renderer.CaptureLocalModel(_playerTransform)
                        : null;
                    if (_localModel == null)
                    {
                        _localModel = _renderer.CreateDefaultModel();
                    }
                }

                _autoRepair = NeedsAutoRepair(_localModel);
            }

            CensorLocalModelIfNeeded();
            if (_autoRepair)
            {
                TryUpgradeAutoModel();
            }

            if (buildEditor)
            {
                var editor = _renderer.GetEditorCustomization(_localModel.Female);
                if (editor != null && _appliedModelRoot != editor.transform)
                {
                    var before = _localModel.CustomizationJson;
                    _renderer.ApplyLocalModel(editor, _localModel);
                    _appliedModelRoot = editor.transform;
                    if (before != _localModel.CustomizationJson)
                    {
                        _lastCommittedModel = Clone(_localModel);
                        QueueModelSave();
                    }
                }
            }

            _lastCommittedModel ??= Clone(_localModel);
            return _localModel;
        }

        /// <summary>Replaces a stored nude local model with the same appearance wearing the first
        /// real item in every nude slot. If no wardrobe template is available, the normal
        /// auto-repair path chooses a fully clothed random preset.</summary>
        private void CensorLocalModelIfNeeded()
        {
            if (CoopPlugin.AllowNsfw.Value || _localModel == null
                || !PresenceAvatarRenderer.IsNude(_localModel))
            {
                return;
            }

            var custom = _renderer.GetEditorCustomization(_localModel.Female);
            var censored = PresenceAvatarRenderer.CensorModel(_localModel, custom);
            if (censored == null)
            {
                _autoRepair = true;
                return;
            }

            _localModel = censored;
            _autoRepair = false;
            _appliedModelRoot = null;
            _lastCommittedModel = Clone(_localModel);
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            _modelGeneration++;
        }

        internal PresenceModelEntry GetLocalModel()
        {
            var model = Clone(EnsureLocalModel(buildEditor: false));
            UpdateLocalPlayerModelState(model);
            return model;
        }

        internal bool CanUndo => _undo.Count > 0;
        internal bool CanRedo => _redo.Count > 0;

        internal CC.CharacterCustomization GetLocalCustomization()
        {
            var model = EnsureLocalModel();
            var custom = _renderer.GetEditorCustomization(model.Female);
            if (custom != null && _appliedModelRoot != custom.transform)
            {
                _renderer.ApplyLocalModel(custom, model);
                _appliedModelRoot = custom.transform;
            }

            return custom;
        }

        internal List<CC.CC_Property> GetLocalSliders()
            => _renderer.GetBlendshapes(GetLocalCustomization());

        internal void SetPreview(bool active)
        {
            if (active && !_previewVisible)
            {
                // Reopening the tab is an explicit request to try the character template again.
                _renderer.ResetEditorFailure();
            }

            _previewVisible = active;
        }

        internal void CommitCustomization()
        {
            var model = EnsureLocalModel();
            RecordChange();
            var custom = GetLocalCustomization();
            if (custom == null)
            {
                return;
            }

            _autoRepair = false;
            _localModel = _renderer.CaptureLocalModel(custom, model.Female, model.ModelIndex);
            _lastCommittedModel = Clone(_localModel);
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            _modelGeneration++;
        }

        internal bool Undo()
        {
            EnsureLocalModel();
            if (_undo.Count == 0)
            {
                return false;
            }

            Push(_redo, _lastCommittedModel ?? _localModel);
            _localModel = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            _lastCommittedModel = Clone(_localModel);
            _appliedModelRoot = null;
            GetLocalCustomization();
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            _modelGeneration++;
            return true;
        }

        internal bool Redo()
        {
            EnsureLocalModel();
            if (_redo.Count == 0)
            {
                return false;
            }

            Push(_undo, _lastCommittedModel ?? _localModel);
            _localModel = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            _lastCommittedModel = Clone(_localModel);
            _appliedModelRoot = null;
            GetLocalCustomization();
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            _modelGeneration++;
            return true;
        }

        internal List<string> GetPresetNames()
        {
            var result = new List<string>();
            var custom = GetLocalCustomization();
            var presets = custom?.Presets?.Presets;
            if (presets == null)
            {
                return result;
            }

            var prefix = EnsureLocalModel().Female ? "Female" : "Male";
            foreach (var preset in presets)
            {
                if (preset != null && (preset.CharacterName ?? "").StartsWith(prefix,
                    StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(preset.CharacterName);
                }
            }

            return result;
        }

        internal void ApplyPreset(string presetName)
        {
            if (string.IsNullOrEmpty(presetName))
            {
                return;
            }

            var custom = GetLocalCustomization();
            var presets = custom?.Presets?.Presets;
            if (presets == null)
            {
                return;
            }

            CC.CC_CharacterData selected = null;
            foreach (var preset in presets)
            {
                if (preset != null && preset.CharacterName == presetName)
                {
                    selected = preset;
                    break;
                }
            }

            var model = PresenceAvatarRenderer.ModelFromPreset(selected);
            if (model == null)
            {
                return;
            }

            RecordChange();
            _autoRepair = false;
            _localModel = model;
            _appliedModelRoot = null;
            GetLocalCustomization();
            _lastCommittedModel = Clone(_localModel);
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            _modelGeneration++;
        }

        internal void SetModel(bool female, int modelIndex)
        {
            EnsureLocalModel();
            var genderChanged = _localModel.Female != female;
            PresenceModelEntry preset = null;
            if (genderChanged)
            {
                preset = _renderer.TryCreateRandomPresetModel(female);
                if (preset == null)
                {
                    // The target gender's wardrobe template is unavailable. Keep the current
                    // appearance instead of committing a payload-less model (which would save
                    // over the player's real look).
                    CoopPlugin.Log.LogWarning("character model change skipped: no usable wardrobe "
                        + "template for the " + (female ? "female" : "male") + " body.");
                    _modelGeneration++;
                    return;
                }
            }

            RecordCurrentChange();
            _localModel.Female = female;
            _localModel.ModelIndex = Mathf.Max(0, modelIndex);
            if (genderChanged)
            {
                _localModel.CustomizationJson = preset.CustomizationJson;
                _localModel.ModelIndex = preset.ModelIndex;
            }

            _autoRepair = false;
            _appliedModelRoot = null;
            GetLocalCustomization();
            _lastCommittedModel = Clone(_localModel);
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            _modelGeneration++;
        }

        internal bool SetSlider(string propertyName, float value)
        {
            EnsureLocalModel();
            RecordChange();
            var custom = GetLocalCustomization();
            if (!_renderer.SetBlendshape(custom, propertyName, value))
            {
                return false;
            }

            _autoRepair = false;
            _localModel = _renderer.CaptureLocalModel(custom, _localModel.Female, _localModel.ModelIndex);
            _lastCommittedModel = Clone(_localModel);
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
            return true;
        }

        internal bool SetHair(int slot, string name)
        {
            if (!_renderer.SetHair(GetLocalCustomization(), slot, name))
            {
                return false;
            }

            CommitCustomization();
            return true;
        }

        internal bool SetApparel(int slot, string name, int material)
        {
            if (!_renderer.SetApparel(GetLocalCustomization(), slot, name, material))
            {
                return false;
            }

            CommitCustomization();
            return true;
        }

        internal bool ClearHair(int slot)
        {
            if (!_renderer.ClearHair(GetLocalCustomization(), slot))
            {
                return false;
            }

            CommitCustomization();
            return true;
        }

        internal bool ClearApparel(int slot)
        {
            if (!_renderer.ClearApparel(GetLocalCustomization(), slot))
            {
                return false;
            }

            CommitCustomization();
            return true;
        }

        internal bool SetHairColor(int slot, Color color)
        {
            if (!_renderer.SetHairColor(GetLocalCustomization(), slot, color))
            {
                return false;
            }

            CommitCustomization();
            return true;
        }

        internal bool SetApparelTint(int slot, Color color)
        {
            if (!_renderer.SetApparelTint(GetLocalCustomization(), slot, color))
            {
                return false;
            }

            CommitCustomization();
            return true;
        }

        internal void SetNsfwAllowed(bool allowed)
        {
            if (CoopPlugin.AllowNsfw.Value == allowed)
            {
                return;
            }

            CoopPlugin.AllowNsfw.Value = allowed;
            EnsureLocalModel();
            if (!allowed && PresenceAvatarRenderer.IsNude(_localModel))
            {
                var preset = _renderer.TryCreateRandomPresetModel(_localModel.Female);
                if (preset != null)
                {
                    RecordChange();
                    _localModel = preset;
                    _autoRepair = false;
                    _appliedModelRoot = null;
                    _lastCommittedModel = Clone(_localModel);
                    QueueModelSave();
                    ModelChanged?.Invoke(Clone(_localModel));
                    _modelGeneration++;
                }
                else
                {
                    _autoRepair = true;
                }
            }

            _renderer.RefreshRemoteAvatars();
        }

        internal void Shutdown()
        {
            if (_shutdown)
            {
                return;
            }

            _shutdown = true;
            if (ReferenceEquals(Active, this))
            {
                Active = null;
            }

            _renderer.Clear();
            ClearPlayerStates();
            _undo.Clear();
            _redo.Clear();
            _localModel = null;
            _lastCommittedModel = null;
            _ipc = null;
            _playerTransform = null;
            _cameraTransform = null;
            _lastHoldComputedFrame = -1;
            ModelChanged = null;
        }

        private Transform ResolvePlayer()
        {
            if (_playerTransform != null)
            {
                return _playerTransform;
            }

            var ipc = SceneRef<InteractionPlayerController>.Get();

            if (ipc == null)
            {
                return null;
            }

            _ipc = ipc;
            _playerTransform = ipc.m_WalkerCtrl != null ? ipc.m_WalkerCtrl.transform : ipc.transform;
            _cameraTransform = ipc.m_Cam?.transform;
            return _playerTransform;
        }

        private void TryUpgradeAutoModel()
        {
            var preset = _renderer.TryCreateRandomPresetModel(_localModel.Female);
            if (preset == null)
            {
                return;
            }

            _localModel = preset;
            _autoRepair = false;
            _appliedModelRoot = null;
            _lastCommittedModel = Clone(_localModel);
            QueueModelSave();
            ModelChanged?.Invoke(Clone(_localModel));
        }

        private void RecordChange()
        {
            EnsureLocalModel();
            RecordCurrentChange();
        }

        /// <summary>History push for a caller that has already ensured the local model. Keeping
        /// the ensure out of SetModel matters: resolving the target gender's preset changes the
        /// renderer's template, and a second EnsureLocalModel would rebuild the old gender's
        /// template only to throw it away.</summary>
        private void RecordCurrentChange()
        {
            Push(_undo, _lastCommittedModel ?? _localModel);
            _redo.Clear();
        }

        private static void Push(List<PresenceModelEntry> history, PresenceModelEntry model)
        {
            if (model == null)
            {
                return;
            }

            history.Add(Clone(model));
            if (history.Count > ModelHistoryLimit)
            {
                history.RemoveAt(0);
            }
        }

        private void QueueModelSave()
        {
            _savePending = true;
            _saveIn = 0.4f;
        }

        private void FlushModelSave(float deltaTime)
        {
            if (!_savePending || _localModel == null)
            {
                return;
            }

            _saveIn -= deltaTime;
            if (_saveIn > 0f)
            {
                return;
            }

            _savePending = false;
            PresenceModelStore.Save(_localModel);
        }

        private static bool NeedsAutoRepair(PresenceModelEntry model)
        {
            return model == null || string.IsNullOrEmpty(model.CustomizationJson)
                || !CoopPlugin.AllowNsfw.Value && PresenceAvatarRenderer.IsNude(model);
        }

        private static PresenceModelEntry Clone(PresenceModelEntry model)
        {
            return model == null
                ? new PresenceModelEntry()
                : new PresenceModelEntry
                {
                    Id = model.Id,
                    Female = model.Female,
                    ModelIndex = model.ModelIndex,
                    CustomizationJson = model.CustomizationJson,
                };
        }

        private static AccessTools.FieldRef<TInstance, TField> TryCreateFieldRef<TInstance, TField>(
            string fieldName)
        {
            try
            {
                return AccessTools.FieldRefAccess<TInstance, TField>(fieldName);
            }
            catch (Exception error)
            {
                CoopLog.Swallow(error);
                return null;
            }
        }

        /// <summary>Returns this frame's local hold state, computing it once per frame so Tick
        /// and TryConsumeLocalHoldChange share the same scan.</summary>
        private byte GetCurrentHoldState()
        {
            var frame = Time.frameCount;
            if (_lastHoldComputedFrame == frame)
            {
                return _lastComputedHoldKind;
            }

            _lastComputedHoldKind = ComputeHoldState();
            _lastHoldComputedFrame = frame;
            return _lastComputedHoldKind;
        }

        private byte ComputeHoldState()
        {
            _holdTypes.Clear();
            _holdCards.Clear();
            if (_ipc == null)
            {
                return (byte)PlayerHoldState.None;
            }

            try
            {
                var active = AppendActiveHeldItem();
                var items = HoldItemsRef != null ? HoldItemsRef(_ipc) : null;
                if (items != null && items.Count > 0)
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (items[i] != null)
                        {
                            _holdTypes.Add((int)items[i].GetItemType());
                        }
                    }

                    return (byte)PlayerHoldState.Items;
                }

                if (active)
                {
                    return (byte)PlayerHoldState.Items;
                }

                var holdingBox = HoldingBoxRef != null ? HoldingBoxRef(_ipc) : null;
                var holdingItemBox = HoldingItemBoxRef != null ? HoldingItemBoxRef(_ipc) : null;
                if (holdingBox != null || holdingItemBox != null)
                {
                    if (holdingItemBox != null)
                    {
                        // Box payload layout: [isBigBox flag, product type]. PlayerState reads the
                        // same two slots when it derives IsHoldingBigBox and HeldItemTypes.
                        _holdTypes.Add(holdingItemBox.m_IsBigBox ? 1 : 0);
                        _holdTypes.Add((int)holdingItemBox.GetItemType());
                    }

                    return (byte)PlayerHoldState.Box;
                }

                var cards = HoldCardsRef != null ? HoldCardsRef(_ipc) : null;
                if (cards != null && cards.Count > 0)
                {
                    for (var i = 0; i < cards.Count; i++)
                    {
                        var card = cards[i];
                        if (card != null && card.m_Card3dUI != null && card.m_Card3dUI.m_CardUI != null)
                        {
                            _holdCards.Add(card.m_Card3dUI.m_CardUI.GetCardData());
                        }
                    }

                    if (_holdCards.Count > 0)
                    {
                        return (byte)PlayerHoldState.Cards;
                    }
                }

                if (ViewAlbumRef != null && ViewAlbumRef(_ipc))
                {
                    return (byte)PlayerHoldState.CardAlbum;
                }
            }
            catch (Exception error)
            {
                CoopLog.Swallow(error);
            }

            return (byte)PlayerHoldState.None;
        }

        private bool AppendActiveHeldItem()
        {
            var active = ActiveSprayRef != null ? ActiveSprayRef(_ipc) : null;
            if (active == null)
            {
                return false;
            }

            var type = (int)active.GetItemType();
            if (_holdTypes.Contains(type))
            {
                return true;
            }

            _holdTypes.Add(type);

            return true;
        }

        private static bool IsFinite(PresenceStateMessage state)
        {
            return state != null && IsFinite(state.Position) && IsFinite(state.CameraPosition)
                && IsFinite(state.Yaw) && IsFinite(state.Speed) && IsFinite(state.CameraRotation);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(Quaternion value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
