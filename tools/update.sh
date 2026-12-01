#!/bin/sh
# update.sh - the clankforth in this folder brought to the latest release (a release's zip has this script at its top):
#
#   ./update.sh              the latest release
#   ./update.sh --check      whether there is a newer one - nothing changed
#   ./update.sh v0.10.7      that release (an older one too)
#
# The zip is checked against the release's SHA256SUMS, then its files put in place one by one (each renamed over the
# old: a clankforth running meanwhile keeps its own). Only the release's files are touched - those its MANIFEST lists;
# one the last release had and this one hasn't is deleted - so a project kept in this folder stays. What changed since
# the version that was here is written to UPDATE-NOTES.md (CHANGELOG.md's sections): read it, or have your tools read
# it, for what a project built on clankforth must change. Needs curl, unzip and sha256sum. CLANKFORTH_REPO names
# another repository (owner/name) to take releases from; GITHUB_TOKEN, if set, is sent to GitHub's API.

usage() {
    sed -n '2,13s/^# \{0,1\}//p' "$0"
}

die() {
    echo "update.sh: $*" >&2
    exit 1
}

# the tag of the repository's latest release (not a pre-release)
latest_tag() {
    if [ -n "${GITHUB_TOKEN:-}" ]; then   # (GitHub's API: 60 asks an hour from an address without one)
        set -- -H "Authorization: Bearer $GITHUB_TOKEN"
    fi
    curl -fsSL "$@" "https://api.github.com/repos/$repo/releases/latest" |
        sed -n 's/.*"tag_name": *"\([^"]*\)".*/\1/p' | head -n 1
}

# the version in this folder: its VERSION file's (CHANGELOG.md's newest section, for a release before it had one);
# nothing for none - not the program's --version: one that can't run here (a library missing) is a version all the same
version_here() {
    if [ -f "$here/VERSION" ]; then
        head -n 1 "$here/VERSION"
    elif [ -f "$here/CHANGELOG.md" ]; then
        sed -n 's/^## \([0-9][0-9.]*\) .*/\1/p' "$here/CHANGELOG.md" | head -n 1
    fi
}

# true if version $1 is older than $2
older() {
    [ "$1" != "$2" ] && [ "$(printf '%s\n%s\n' "$1" "$2" | sort -V | head -n 1)" = "$1" ]
}

# CHANGELOG.md's sections after version $2 (the one that was here), from the file $1: its newest first
notes_since() {
    awk -v old="$2" '
        /^## / { if ($2 == old) exit; on = ($2 != "Unreleased") }
        on' "$1"
}

# the new release's files put in place: those the old MANIFEST listed and the new one doesn't, deleted (but never an
# updater: going back to a release before it had one leaves it here)
install_files() {
    src=$1
    if [ -f "$here/MANIFEST" ]; then
        grep -Fxv -f "$src/MANIFEST" "$here/MANIFEST" | while IFS= read -r gone; do
            case $gone in
            update.sh | update.ps1 | update.cmd) ;;
            *) rm -f "$here/$gone" ;;
            esac
        done
    fi
    while IFS= read -r f; do
        mkdir -p "$(dirname "$here/$f")" &&
            cp -p "$src/$f" "$here/$f.updating" &&
            mv -f "$here/$f.updating" "$here/$f" || die "couldn't put $f in place (the rest not done: run it again)"
    done <"$src/MANIFEST"
}

main() {
    here=$(cd "$(dirname "$0")" && pwd)
    repo=${CLANKFORTH_REPO:-ArnautDaniel/ClankForth}
    check=0
    want=
    for a in "$@"; do
        case $a in
        --check | -check) check=1 ;;
        -h | --help) usage; exit 0 ;;
        v[0-9]*) want=$a ;;
        *) die "what is \"$a\"? (--check, or a release's tag: v0.10.7)" ;;
        esac
    done
    case $(uname -m) in
    x86_64 | amd64) platform=linux-x86_64 ;;
    aarch64 | arm64) platform=linux-arm64 ;;
    *) die "no release is built for $(uname -m)" ;;
    esac
    for tool in curl unzip sha256sum; do
        command -v "$tool" >/dev/null || die "it needs $tool"
    done

    have=$(version_here)
    named=$want
    [ -n "$want" ] || want=$(latest_tag)
    [ -n "$want" ] || die "no latest release found at github.com/$repo"
    new=${want#v}
    if [ "$new" = "$have" ]; then
        echo "clankforth $have: up to date"
        exit 0
    fi
    if [ -z "$named" ] && [ -n "$have" ] && older "$new" "$have"; then   # (a build newer than any release)
        echo "clankforth $have: newer than the latest release ($new)"
        exit 0
    fi
    if [ "$check" = 1 ]; then
        echo "clankforth ${have:-(none here)} -> $new: run ./update.sh to update"
        exit 0
    fi

    tmp=$(mktemp -d "$here/.update.XXXXXX")
    trap 'rm -rf "$tmp"' EXIT
    name=clankforth-$new-$platform
    base=https://github.com/$repo/releases/download/$want
    echo "clankforth ${have:-(none here)} -> $new: downloading $name.zip"
    curl -fsSL -o "$tmp/$name.zip" "$base/$name.zip" || die "no $name.zip in release $want"
    curl -fsSL -o "$tmp/SHA256SUMS" "$base/SHA256SUMS" || die "no SHA256SUMS in release $want"
    grep "  $name.zip\$" "$tmp/SHA256SUMS" >"$tmp/sum" || die "SHA256SUMS doesn't name $name.zip"
    (cd "$tmp" && sha256sum -c --quiet sum) || die "$name.zip isn't the release's (its SHA-256 differs)"
    unzip -q "$tmp/$name.zip" -d "$tmp/x"
    src=$tmp/x/$name
    [ -x "$src/clankforth" ] || die "$name.zip has no $name/clankforth"
    if [ ! -f "$src/MANIFEST" ]; then   # (a release before MANIFEST: its files, whatever they are)
        (cd "$src" && find . -type f | sed 's|^\./||' | sort >MANIFEST && echo MANIFEST >>MANIFEST)
    fi

    install_files "$src"

    if [ -z "$have" ]; then
        echo "clankforth $new installed"
    elif older "$new" "$have"; then
        echo "clankforth $have -> $new: back to an older release (no notes written)"
    else
        {
            echo "# clankforth $have -> $new"
            echo
            if [ "${have%.*}" != "${new%.*}" ]; then
                echo "**The minor version moved (${have%.*} -> ${new%.*}): a program built on clankforth may need"
                echo "changes.** Each entry below says what; docs/hosts.md says how, for a program that embeds it."
            else
                echo "A patch release: nothing a program built on clankforth must change."
            fi
            echo
            echo "What changed since $have (CHANGELOG.md's sections):"
            echo
            notes_since "$here/CHANGELOG.md" "$have"
        } >"$here/UPDATE-NOTES.md"
        echo "clankforth $have -> $new: done - what changed is in UPDATE-NOTES.md"
        [ "${have%.*}" = "${new%.*}" ] || echo "the minor version moved: read UPDATE-NOTES.md before running a program on it"
    fi
}

# (all of it read before any of it runs: the script itself is among the files put in place)
main "$@"
exit
