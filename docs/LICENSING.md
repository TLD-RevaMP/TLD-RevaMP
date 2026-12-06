# Credits and licence

## TLD RevaMP

Copyright (c) 2026 Normal99. TLD RevaMP is free software under the **GNU General Public License, version 3**
(GPL-3.0): see [COPYING](../COPYING). If you share RevaMP — changed or not — you share its source under the same
licence. That includes other mods: a mod that uses RevaMP's code, such as the multiplayer mod API in
`TLDRevamp.Multiplayer.dll`, must be released under GPL-3.0 or a GPL-3.0-compatible licence (see
[MODDING-MULTIPLAYER.md](MODDING-MULTIPLAYER.md)).

## The Long Drive

The Long Drive is by Gab and Genesz. RevaMP is an unofficial fan project, not made, endorsed or supported by them; it
contains no game files or game code, and every player needs their own copy of the game.

## Bundled third-party code

Bundled unmodified in the release zip, each under its own licence (texts in [packaging/licenses](../packaging/licenses),
shipped as `BepInEx/licenses`): BepInEx 5 (MIT) with HarmonyX, MonoMod and Mono.Cecil (MIT), and UnityDoorstop
(`winhttp.dll`, LGPL-2.1, source at https://github.com/NeighTools/UnityDoorstop).

The FSR 3.1 native AA option is AMD FidelityFX FSR 3.1 (MIT) through Nico de Poel's FSR3Unity (MIT), built into
`TLDRevamp.dll`; its shaders are rebuilt with `tools/fsr3bundle`.

The Long Drive itself, BepInEx, HarmonyX and UnityDoorstop keep their own licences; none of their code is in this
repository.

## Thanks

The parked-trailer creep fix, trailer brakes and the optional driving assists (trailer sway reduction, roll
correction, traction control) follow ideas from *Long Haul Overhaul* by QuantumRage & Wisher; they are written anew
here and no code from it is included.

Thanks also to Killenger for his TLDAutopilot mod, used in testing.
