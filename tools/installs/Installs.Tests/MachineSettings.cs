using System.Runtime.CompilerServices;

namespace TLDInstalls.Tests;

/// The tests never read this machine's tools.env or tools/local.env: on the test machines it sets TLD_GAME_SOURCE (copies
/// from the frozen game), which made a copy's branch label "beta" where the test expects Steam's (failed only locally).
static class MachineSettings
{
    [ModuleInitializer]
    internal static void Ignore() => Env.SetFileSettings(new Dictionary<string, string>());
}
