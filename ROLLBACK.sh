#!/bin/sh
# Git for Windows: ./ROLLBACK.sh ["C:\\path\\to\\F1 25"]
# The native dialog asks for confirmation, then revalidates the entire profile.
set -eu
case "$0" in */*) cd -- "${0%/*}" ;; esac
if [ "$#" -gt 1 ]; then echo "Expected zero or one game directory." >&2; exit 2; fi
exec ./Launcher.exe --restore-original "$@"
