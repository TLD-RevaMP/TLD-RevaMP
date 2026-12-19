"""Compile the production role transition against the lock tests' game surfaces."""
from pathlib import Path
import sys

source = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.cs').read_text(encoding='utf-8')


def method(name, result='void'):
    signature = ' static ' + result + ' ' + name + '('
    start = source.rfind('\n', 0, source.index(signature)) + 1
    brace = source.index('{', start)
    depth = 1
    end = brace + 1
    while depth:
        depth += (source[end] == '{') - (source[end] == '}')
        end += 1
    return source[start:end]


assert '                TickPoseLock(e);' in source, 'loaded proxies must check the game lock every tick'
# the dormant pass lives with the placed objects since 84b80c7 (Entities.Placed.cs: DormantTick)
placed = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.Placed.cs').read_text(encoding='utf-8')
assert 'e.ReceivedStateEpoch == e.Epoch && LockedWorld(e,' in placed, 'dormant locks must respect the epoch'
target = Path(sys.argv[1])
target.parent.mkdir(parents=True, exist_ok=True)
roles = method('SetProxy') + '\n' + method('ApplyProxyBodies')
roles += '\n' + method('ForgetProxyMap<T>') + '\n' + method('ForgetProxyMaps') + '\n' + method('RefreshProxyMaps')
roles += '\n' + method('RefuseClaim')
roles += '\n' + source[source.index('        /// An Owner message for an object not here at that moment'):source.index('        private static void ClientAdd(NetReader r)')]
owner_method = method('ClientOwner')
owner = owner_method[owner_method.index('{') + 1:owner_method.rindex('}')]
roles += '\n        static void ApplyOwner(NetReader r) {\n' + owner + '\n        }\n'
control = source.split('bool control = ', 1)[1].split(';', 1)[0].replace('e.SentMoving', 'sentMoving')
roles += '\n        private static bool SampleControl(bool lockChange, bool wStored, bool wHeld, bool wSig, bool wSpray, bool wDriver, bool velocityMoving, bool sentMoving, bool wHand = false) => ' + control + ';\n'
source = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.Cargo.cs').read_text(encoding='utf-8')
cargo_claim = method('ClaimCargo', 'bool')
roles += '\n' + method('IsHeld', 'bool')
source = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.Leases.cs').read_text(encoding='utf-8')
source = source[source.index('        private static class PickupClaim'):]
roles += '\n' + method('Prefix').replace('Prefix(', 'PickupPrefix(')
source = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.Attach.cs').read_text(encoding='utf-8')

roles += '\n' + method('CascadeOwner')
source = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.Features.cs').read_text(encoding='utf-8')
for name in ['ChooseRabbitOwner', 'ServerRabbitState', 'SendRabbitSnapshot']:
    roles += '\n' + method(name)
for name in ['RabbitHandoverActive', 'CaptureRabbitSnapshot']:
    roles += '\n' + next(line for line in source.splitlines() if ' static ' in line and name + '(' in line)
roles += '\n        internal static void SendToServer(NetWriter w, bool reliable) => ToServer(w, reliable);\n'

target.write_text('using System;\nusing UnityEngine;\nusing System.Collections.Generic;\nnamespace TLDRevamp.Net { public static partial class Entities {\n' +
                  roles + '\n} }\n', encoding='utf-8', newline='\n')

# Compile the cargo transaction on its owner, with the same named kernel seams as production.
features = (Path(__file__).resolve().parents[2] / 'src/TLDRevamp/Net/Entities.Features.cs').read_text(encoding='utf-8')
names = ('IsCargoBody', 'CargoRidesParent', 'CargoLimbs', 'CargoLimp', 'SetCargoProxy', 'CargoLocalId', 'WriteCargoClaim', 'SendCargoRequest', 'CargoClaimSent', 'CargoGentleInCar')
boundaries = '\n'.join(next(line for line in features.splitlines() if ' static ' in line and (name + '(' in line or name + ' =>' in line)) for name in names)
with target.open('a', encoding='utf-8') as output:
    output.write('namespace TLDRevamp.Net { public static partial class Entities {\n' + boundaries + '\n} internal static partial class EntityCargoInteraction {\n' + cargo_claim + '\n} }')
