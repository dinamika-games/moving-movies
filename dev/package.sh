#!/usr/bin/env bash
# Packages Moving Movies and Moving Movies Dimmer for release: self-contained, single-file
# builds (no .NET installation needed) for Linux, Windows and macOS (Apple Silicon and Intel),
# each zipped with the license and the third-party notices. Moving Movies carries the pose
# models; the Dimmer carries libdatachannel instead, which native/libdatachannel/build.sh must
# have built for each rid into artifacts/native/<rid>/ (CI builds them on each platform).
#
# Usage: dev/package.sh VERSION [rid ...]
#   rids default to: linux-x64 win-x64 osx-arm64 osx-x64
#   output: dist/moving-movies-VERSION-<platform>.zip and
#           dist/moving-movies-dimmer-VERSION-<platform>.zip
#
# The macOS packages hold an unsigned MovingMovies.app or "MovingMovies Dimmer.app"; the release
# workflow signs and notarizes them with the organization's shared workflow (zips matching
# *macos*.zip).
set -euo pipefail
cd "$(dirname "$0")/.."

version="${1:?usage: dev/package.sh VERSION [rid ...]}"
shift
rids=("$@")
[ ${#rids[@]} -eq 0 ] && rids=(linux-x64 win-x64 osx-arm64 osx-x64)

size() { stat -c %s "$1" 2>/dev/null || stat -f %z "$1"; }

# A model that is only a Git LFS pointer would make a package without poses.
for model in models/*.onnx; do
  if [ "$(size "$model")" -lt 1000000 ]; then
    echo "error: $model is a Git LFS pointer; run git lfs pull" >&2
    exit 1
  fi
done

# Without libdatachannel the Dimmer would start, but never pair.
for rid in "${rids[@]}"; do
  if ! ls "artifacts/native/$rid/"*datachannel* > /dev/null 2>&1; then
    echo "error: libdatachannel is not built for $rid; run native/libdatachannel/build.sh $rid" >&2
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

# License, notices and the license texts of everything each app carries.
notices=build/package/notices
for app in app dimmer; do
  mkdir -p "$notices/$app/licenses"
  cp LICENSE THIRD_PARTY_NOTICES.md "$notices/$app/"
done
# Moving Movies: ONNX Runtime and the pose models.
mkdir -p "$notices/app/licenses/onnxruntime"
cp models/README.md "$notices/app/licenses/models-README.md"
ort_version="$(sed -n 's/.*Include="Microsoft.ML.OnnxRuntime" Version="\([^"]*\)".*/\1/p' src/MovingMovies.Vision/MovingMovies.Vision.csproj)"
ort_dir="${NUGET_PACKAGES:-$HOME/.nuget/packages}/microsoft.ml.onnxruntime/${ort_version}"
dotnet restore src/MovingMovies.Vision > /dev/null
cp "${ort_dir}/LICENSE" "${ort_dir}/ThirdPartyNotices.txt" "$notices/app/licenses/onnxruntime/"
# Moving Movies Dimmer: libdatachannel and what is built into it.
dc=third-party/libdatachannel
licenses="$notices/dimmer/licenses/libdatachannel"
mkdir -p "$licenses"
cp "$dc/LICENSE" "$licenses/LICENSE-libdatachannel"
cp "$dc/deps/libjuice/LICENSE" "$licenses/LICENSE-libjuice"
cp "$dc/deps/usrsctp/LICENSE.md" "$licenses/LICENSE-usrsctp.md"
cp "$dc/deps/plog/LICENSE" "$licenses/LICENSE-plog"
cp third-party/mbedtls/LICENSE "$licenses/LICENSE-mbedtls"

# package PROJECT EXECUTABLE FOLDER APP_BUNDLE INFO_PLIST ZIP_PREFIX NOTICES RID
package() {
  local project=$1 executable=$2 folder=$3 bundle=$4 plist=$5 prefix=$6 notes=$7 rid=$8
  local out="build/package/$rid/$prefix" platform
  echo "== $prefix $rid"
  dotnet publish "$project" -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true ${version_args[@]+"${version_args[@]}"} -o "$out/publish"

  case "$rid" in
    linux-x64) platform=linux-x86_64 ;;
    win-x64) platform=windows-x86_64 ;;
    osx-arm64) platform=macos-arm64 ;;
    osx-x64) platform=macos-x86_64 ;;
    *) platform="$rid" ;;
  esac
  local zip="$PWD/dist/${prefix}-${version#v}-${platform}.zip"

  case "$rid" in
    osx-*)
      # A macOS app bundle: code in Contents/MacOS (signed by the notarization), the models
      # (if any) in Contents/Resources, and an Info.plist.
      local app="$out/stage/$bundle"
      mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
      if [ -d "$out/publish/models" ]; then cp -R "$out/publish/models" "$app/Contents/Resources/"; fi
      find "$out/publish" -maxdepth 1 -type f -exec cp {} "$app/Contents/MacOS/" \;
      chmod +x "$app/Contents/MacOS/$executable"
      sed "s/@VERSION@/${numeric}/g" "$plist" > "$app/Contents/Info.plist"
      ;;
    *)
      mkdir -p "$out/stage"
      cp -R "$out/publish" "$out/stage/$folder"
      ;;
  esac
  cp -R "$notes/." "$out/stage/"
  rm -f "$zip"
  (cd "$out/stage" && zip -q -r -y "$zip" .)
  rm -rf "$out"
}

for rid in "${rids[@]}"; do
  package src/MovingMovies.App MovingMovies MovingMovies MovingMovies.app \
    dev/macos/Info.plist moving-movies "$notices/app" "$rid"
  package src/MovingMovies.Dimmer MovingMovies.Dimmer MovingMoviesDimmer "MovingMovies Dimmer.app" \
    dev/macos/Dimmer.Info.plist moving-movies-dimmer "$notices/dimmer" "$rid"
done

ls -l dist
