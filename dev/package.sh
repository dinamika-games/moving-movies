#!/usr/bin/env bash
# Packages Moving Movies for release: self-contained, single-file builds (no .NET installation
# needed) for Linux, Windows and macOS (Apple Silicon and Intel), each zipped with the license,
# the third-party notices and the bundled pose models.
#
# Usage: dev/package.sh VERSION [rid ...]
#   rids default to: linux-x64 win-x64 osx-arm64 osx-x64
#   output: dist/moving-movies-VERSION-<platform>.zip
#
# The macOS packages hold an unsigned MovingMovies.app; the release workflow signs and
# notarizes them with the organization's shared workflow (zips matching *macos*.zip).
set -euo pipefail
cd "$(dirname "$0")/.."

version="${1:?usage: dev/package.sh VERSION [rid ...]}"
shift
rids=("$@")
[ ${#rids[@]} -eq 0 ] && rids=(linux-x64 win-x64 osx-arm64 osx-x64)

# A model that is only a Git LFS pointer would make a package without poses.
for model in models/*.onnx; do
  if [ "$(stat -c %s "$model" 2>/dev/null || stat -f %z "$model")" -lt 1000000 ]; then
    echo "error: $model is a Git LFS pointer; run git lfs pull" >&2
    exit 1
  fi
done

# Only a release number (v1.2.3) becomes the assembly and bundle version; a dry run is
# named after the commit and keeps the default version.
numeric="${version#v}"
version_args=()
if [[ "$numeric" =~ ^[0-9]+(\.[0-9]+){1,3}$ ]]; then
  version_args=(-p:Version="$numeric")
else
  # Not a release (e.g. a commit hash in CI): the version of Directory.Build.props.
  numeric="$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' Directory.Build.props)"
fi

rm -rf build/package dist
mkdir -p build/package dist

# License, notices and the license texts of everything we distribute.
notices=build/package/notices
mkdir -p "$notices/licenses/onnxruntime"
cp LICENSE THIRD_PARTY_NOTICES.md "$notices/"
cp models/README.md "$notices/licenses/models-README.md"
ort_version="$(sed -n 's/.*Include="Microsoft.ML.OnnxRuntime" Version="\([^"]*\)".*/\1/p' src/MovingMovies.Vision/MovingMovies.Vision.csproj)"
ort_dir="${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.ml.onnxruntime/${ort_version}"

for rid in "${rids[@]}"; do
  echo "== $rid"
  out="build/package/$rid"
  dotnet publish src/MovingMovies.App -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true "${version_args[@]}" -o "$out/publish"
  # The ONNX Runtime package is restored by the publish above.
  if [ ! -f "$notices/licenses/onnxruntime/LICENSE" ]; then
    cp "${ort_dir}/LICENSE" "${ort_dir}/ThirdPartyNotices.txt" "$notices/licenses/onnxruntime/"
  fi

  case "$rid" in
    linux-x64) platform=linux-x86_64 ;;
    win-x64) platform=windows-x86_64 ;;
    osx-arm64) platform=macos-arm64 ;;
    osx-x64) platform=macos-x86_64 ;;
    *) platform="$rid" ;;
  esac
  zip="$PWD/dist/moving-movies-${version#v}-${platform}.zip"

  case "$rid" in
    osx-*)
      # A macOS app bundle: code in Contents/MacOS (signed by the notarization), the models
      # in Contents/Resources, and an Info.plist that asks for the camera.
      app="$out/stage/MovingMovies.app"
      mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
      cp -R "$out/publish/models" "$app/Contents/Resources/"
      find "$out/publish" -maxdepth 1 -type f -exec cp {} "$app/Contents/MacOS/" \;
      chmod +x "$app/Contents/MacOS/MovingMovies"
      sed "s/@VERSION@/${numeric}/g" dev/macos/Info.plist > "$app/Contents/Info.plist"
      ;;
    *)
      mkdir -p "$out/stage"
      cp -R "$out/publish" "$out/stage/MovingMovies"
      ;;
  esac
  cp -R "$notices/." "$out/stage/"
  rm -f "$zip"
  (cd "$out/stage" && zip -q -r -y "$zip" .)
  rm -rf "$out"
done

ls -l dist
