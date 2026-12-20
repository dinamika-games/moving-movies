#!/bin/sh
# Builds the GitHub Pages site into OUT: every version of the recorder at recorder/vN/, so that
# phones keep working with dimmers that are still on an older version. The current version
# (PROTOCOL_VERSION in web/recorder/protocol.js) comes from this checkout; an older version N
# from the git tag recorder-vN, its last commit, built with the build.sh of that commit.
#
# Usage: dev/build-pages.sh OUT
set -eu
REPO=$(cd "$(dirname "$0")/.." && pwd)
OUT=${1:?usage: dev/build-pages.sh OUT}
CURRENT=$(sed -n 's/^export const PROTOCOL_VERSION = \([0-9]*\);$/\1/p' "$REPO/web/recorder/protocol.js")
[ -n "$CURRENT" ] || { echo "No PROTOCOL_VERSION in web/recorder/protocol.js" >&2; exit 1; }

rm -rf "$OUT"
mkdir -p "$OUT/recorder"
"$REPO/web/recorder/build.sh" "$OUT/recorder/v$CURRENT" "$REPO/models"

WORK=$(mktemp -d)
trap 'git -C "$REPO" worktree prune; rm -rf "$WORK"' EXIT
VERSION=1
while [ "$VERSION" -lt "$CURRENT" ]; do
  TAG=recorder-v$VERSION
  if ! git -C "$REPO" rev-parse -q --verify "refs/tags/$TAG" > /dev/null; then
    echo "The tag $TAG of the recorder's version $VERSION is missing (git fetch --tags)" >&2
    exit 1
  fi
  # NOTE: The models are the same (Git LFS) and come from this checkout.
  git -C "$REPO" worktree add -q --detach "$WORK/v$VERSION" "$TAG"
  BUILD=$(git -C "$REPO" rev-parse --short "$TAG") \
    "$WORK/v$VERSION/web/recorder/build.sh" "$OUT/recorder/v$VERSION" "$REPO/models"
  git -C "$REPO" worktree remove --force "$WORK/v$VERSION"
  VERSION=$((VERSION + 1))
done

cat > "$OUT/index.html" <<HTML
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Moving Movies</title>
</head>
<body>
  <p><a href="https://github.com/dinamika-games/moving-movies">Moving Movies</a>: the movie dims
    when you stop moving.</p>
  <p>The phone's page for Moving Movies Dimmer is here. Open it by scanning the QR code that
    Moving Movies Dimmer shows on the computer.</p>
</body>
</html>
HTML
echo "Site in $OUT (recorder versions 1 to $CURRENT)"
