using Photon.Pun;

namespace REPOTweaks
{
    /// <summary>
    /// Everything in this mod runs on the host only. Clients need no copy of the
    /// mod: the host drives them through RPCs the vanilla game already accepts
    /// from the master client.
    /// </summary>
    internal static class Host
    {
        /// <summary>True for the master client in multiplayer, or in singleplayer.</summary>
        internal static bool IsAuthority => SemiFunc.IsMasterClientOrSingleplayer();

        /// <summary>True only for the master client of a multiplayer session.</summary>
        internal static bool IsMultiplayerHost => SemiFunc.IsMultiplayer() && PhotonNetwork.IsMasterClient;
    }
}
