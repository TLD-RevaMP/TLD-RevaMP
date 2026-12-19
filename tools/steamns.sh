#!/bin/sh
# A second Steam client beside the first, for the SAME Linux user and without root: its own user, network and mount
# namespace (tools/README.md, "A second Steam account for the same Linux user").
#
#   tools/steamns.sh hold RUNDIR         the namespace itself: pasta in the foreground (a user service's main process)
#   tools/steamns.sh wait RUNDIR         until the namespace is up (a dependent service's ExecStartPre)
#   tools/steamns.sh enter RUNDIR CMD..  run CMD inside, as yourself, in the current directory
#   tools/steamns.sh status RUNDIR       up or not, and its addresses
#
# Why each part:
#   network  A game reaches its Steam client on 127.0.0.1:57343 (fixed in Steam's client library); one Steam per
#            network namespace can hold that port. pasta gives the namespace user-mode networking: out to the internet
#            (Steam's servers, its relays) and DNS through the host's resolver (198.51.100.1 inside); in, only the bridge
#            ports (TLD_STEAMNS_PORTS, default 27200-27209) from the host's 127.0.0.1 to the namespace's 127.0.0.1.
#   /dev/shm Steam names its shared memory by user id (u<uid>-ValveIPCSharedObj-Steam): two clients of one user would
#            share it. The namespace has a /dev/shm of its own.
#   Steam's folders
#            Steam and the games find their client through ~/.steam and ~/.local/share/Steam. With
#            TLD_STEAMNS_HOME=<dir> the namespace shows <dir>/.steam and <dir>/.local/share/Steam at those two paths
#            (the second client's own login, config and client files), with the first client's compatibilitytools.d and
#            Steamworks Shared mounted read-only into it. The client and the games started inside see the same paths as
#            anywhere else, so no tool path changes; the first client never sees any of it.
#   user     pasta's namespace maps you to root, and Steam refuses to run as root: a nested user namespace (bwrap)
#            maps you to yourself, and holds the mount namespace.
# pasta spawns the namespace (SELinux confines it: it may not join one another program made) with --no-pidns, so
# everything inside keeps the host's process ids and /proc (Wine needs /proc/self; the test guard tracks host pids).
# Entering takes two steps: pasta's user and network namespace first (you are root there, which allows the second),
# then the nested user and mount namespace (you again, no capabilities left).
set -eu

die() { echo "steamns: $*" >&2; exit 1; }
[ $# -ge 2 ] || die "usage: $0 hold|wait|enter|status RUNDIR [CMD...]"
action=$1 run=$2; shift 2

pids_ok() {
    [ -s "$run/ns.pid" ] && [ -s "$run/userns.pid" ] || return 1
    h=$(cat "$run/ns.pid") b=$(cat "$run/userns.pid")
    [ "$(cat "/proc/$h/comm" 2>/dev/null)" = sleep ] && [ "$(cat "/proc/$b/comm" 2>/dev/null)" = bwrap ] || return 1
    # inside a namespace of its own, not ours
    [ "$(readlink "/proc/$h/ns/net")" != "$(readlink /proc/self/ns/net)" ]
}

case "$action" in
hold)
    command -v pasta >/dev/null && command -v bwrap >/dev/null || die "needs pasta (passt) and bwrap (bubblewrap)"
    mkdir -p "$run"; chmod 700 "$run"
    rm -f "$run/ns.pid" "$run/userns.pid"
    # the bridge ports forwarded in (the test guard refuses a game whose port is outside)
    echo "${TLD_STEAMNS_PORTS:-27200-27209}" > "$run/ports"
    printf '# DNS inside the Steam namespace: pasta forwards 198.51.100.1:53 to the host resolver\nnameserver 198.51.100.1\noptions edns0\n' > "$run/resolv.conf"
    # where /etc/resolv.conf really is: systemd-resolved's folder gets an own copy (a bind of the single file breaks
    # when resolved replaces it); otherwise the file itself
    real=$(readlink -f /etc/resolv.conf)
    set -- --unshare-user --uid "$(id -u)" --gid "$(id -g)" --dev-bind / / --perms 1777 --tmpfs /dev/shm
    case "$real" in
        /run/systemd/resolve/*) set -- "$@" --tmpfs /run/systemd/resolve --ro-bind "$run/resolv.conf" /run/systemd/resolve/stub-resolv.conf --ro-bind "$run/resolv.conf" /run/systemd/resolve/resolv.conf ;;
        *) set -- "$@" --ro-bind "$run/resolv.conf" "$real" ;;
    esac
    if [ -n "${TLD_STEAMNS_HOME:-}" ]; then
        s=$HOME/.local/share/Steam
        mkdir -p "$TLD_STEAMNS_HOME/.local/share/Steam/compatibilitytools.d" "$TLD_STEAMNS_HOME/.local/share/Steam/steamapps/common/Steamworks Shared" \
                 "$TLD_STEAMNS_HOME/.steam" "$run/first-compat" "$run/first-shared"
        # the first client's folders, set aside under the run folder before the second client's cover them
        set -- "$@" --ro-bind "$s/compatibilitytools.d" "$run/first-compat" --ro-bind "$s/steamapps/common/Steamworks Shared" "$run/first-shared" \
            --bind "$TLD_STEAMNS_HOME/.local/share/Steam" "$s" --bind "$TLD_STEAMNS_HOME/.steam" "$HOME/.steam" \
            --ro-bind "$run/first-compat" "$s/compatibilitytools.d" --ro-bind "$run/first-shared" "$s/steamapps/common/Steamworks Shared"
    fi
    exec pasta --foreground --quiet -4 --no-pidns --config-net -a 198.51.100.2/24 -g 198.51.100.1 \
        --map-host-loopback 198.51.100.1 --dns-forward 198.51.100.1 \
        -t "127.0.0.1/${TLD_STEAMNS_PORTS:-27200-27209}" --host-lo-to-ns-lo -u none -T none -U none -- \
        bwrap "$@" -- \
        /bin/sh -c 'read -r p x < /proc/self/stat; echo "$PPID" > "$1/userns.pid"; echo "$p" > "$1/ns.pid"; exec sleep infinity' holder "$run"
    ;;
wait)
    i=0
    until pids_ok; do
        i=$((i + 1)); [ $i -le 100 ] || die "the namespace in $run did not come up"
        sleep 0.1
    done
    ;;
enter)
    [ $# -ge 1 ] || die "enter: no command"
    pids_ok || die "the namespace in $run is not up (start its service)"
    exec nsenter -t "$b" -U -n --preserve-credentials -- \
        nsenter -t "$h" -U -m --preserve-credentials --wdns="$PWD" -- "$@"
    ;;
status)
    if pids_ok; then
        echo "up: holder $h, network $(readlink "/proc/$h/ns/net")"
        nsenter -t "$b" -U -n --preserve-credentials -- ip -4 -br addr show
    else
        echo "down"; exit 3
    fi
    ;;
*) die "unknown action $action" ;;
esac
