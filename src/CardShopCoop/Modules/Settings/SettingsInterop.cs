using CardShopCoop.Runtime;

namespace CardShopCoop.Modules.Settings
{
    /// <summary>Non-fabricating lookup for the scene-owned settings manager. Cashier counters and
    /// play tables are addressed by their live objects; this module no longer owns a placement-key
    /// boundary.</summary>
    internal static class SettingsInterop
    {
        internal static ShelfManager FindShelfManager()
            => SceneRef<ShelfManager>.Get();

        /// <summary>The game manager, preferring the scene-ref cache over the static assigned in
        /// Awake. Never calls <c>CSingleton&lt;T&gt;.Instance</c>, which fabricates an empty
        /// manager when the real one is not resolvable.</summary>
        internal static CGameManager FindGameManager()
        {
            var manager = SceneRef<CGameManager>.Get();
            return manager != null ? manager : CGameManager.m_Instance;
        }

        internal static bool IsSceneReady
        {
            get
            {
                var manager = FindShelfManager();
                return manager != null && manager.m_FinishLoadingObjectData
                    && manager.m_CashierCounterList != null && manager.m_PlayTableList != null
                    && CPlayerData.m_SetGameEventPriceList != null;
            }
        }
    }
}
