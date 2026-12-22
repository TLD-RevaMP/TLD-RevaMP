namespace TLDRevamp.Net
{
    /// When this machine's mod session (ModObjects.SessionStart) starts: from then on mods' shares, records and events go to
    /// the host. A joiner waits until its Ready has gone to the host. The host drops a player's mod messages until it has
    /// that player's Ready (MpServer.MessageModObjects), and a share it drops is never sent again: the object stays pending
    /// here with no id and never reaches anyone. The connection is reliable and in order, so whatever is sent after Ready
    /// reaches the host after it, when the player is accepted.
    internal static class ModSessionGate
    {
        internal static bool MayStart(bool inSession, bool hasPlayer, bool joiner, bool readySent, bool waitForReady) =>
            inSession && hasPlayer && (!joiner || readySent || !waitForReady);

        /// Whether a session stop resets the mod objects (ModObjects.Reset). Hosting and joining stop first (Mp.Host,
        /// Mp.Join) even when no session runs; a reset then removed every object mods had shared before the session,
        /// the ones meant to go out with it (MpApi.Share). Only a session that existed is reset.
        internal static bool ResetOnStop(bool hadSession, bool keepWithoutSession) => hadSession || !keepWithoutSession;
    }
}
