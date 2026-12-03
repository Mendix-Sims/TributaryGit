#!/usr/bin/env bash

set -euo pipefail

cd build

mkdir -p TributaryGit.app/Contents/Resources
mv TributaryGit TributaryGit.app/Contents/MacOS
cp resources/app/App.icns TributaryGit.app/Contents/Resources/App.icns
sed "s/TRIBUTARYGIT_VERSION/$VERSION/g" resources/app/App.plist > TributaryGit.app/Contents/Info.plist
rm -rf TributaryGit.app/Contents/MacOS/{TributaryGit.dsym,*.pdb}

case "$RUNTIME" in
  osx-arm64) ARCH=arm64 ;;
  osx-x64)   ARCH=x86_64 ;;
  *) echo "Unsupported RUNTIME: $RUNTIME" >&2; exit 1 ;;
esac

clang -arch "$ARCH" ../tools/setsid-macos/setsid.c -o TributaryGit.app/Contents/MacOS/setsid -mmacosx-version-min=13.0

ZIP="tributarygit_$VERSION.$RUNTIME.zip"

if [[ -n "${MACOS_SIGN_IDENTITY:-}" ]]; then
  # Developer ID signing with the hardened runtime: inner binaries first, then the bundle.
  echo "Signing with: $MACOS_SIGN_IDENTITY"
  SIGN=(codesign --force --timestamp --options runtime --entitlements resources/app/App.entitlements --sign "$MACOS_SIGN_IDENTITY")
  while IFS= read -r -d '' f; do
    "${SIGN[@]}" "$f"
  done < <(find TributaryGit.app/Contents/MacOS -type f \( -name '*.dylib' -o -name 'setsid' \) -print0)
  "${SIGN[@]}" TributaryGit.app/Contents/MacOS/TributaryGit
  "${SIGN[@]}" TributaryGit.app
  codesign --verify --deep --strict --verbose=2 TributaryGit.app

  if [[ -n "${APPLE_ID:-}" && -n "${APPLE_TEAM_ID:-}" && -n "${APPLE_APP_PASSWORD:-}" ]]; then
    echo "Notarizing..."
    ditto -c -k --keepParent TributaryGit.app notarize.zip
    xcrun notarytool submit notarize.zip --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" \
      --password "$APPLE_APP_PASSWORD" --wait --timeout 30m
    rm notarize.zip
    xcrun stapler staple TributaryGit.app
    spctl --assess --type execute --verbose=2 TributaryGit.app
  else
    echo "::warning::Signed but not notarized (APPLE_ID / APPLE_TEAM_ID / APPLE_APP_PASSWORD not set); Gatekeeper will still warn."
  fi
else
  echo "::warning::No MACOS_SIGN_IDENTITY: using an ad-hoc signature; Gatekeeper will warn on other Macs."
  codesign --force --deep --sign - TributaryGit.app
  codesign --verify --deep --strict --verbose=2 TributaryGit.app
fi

# ditto keeps the signature, extended attributes and the stapled ticket intact
ditto -c -k --keepParent TributaryGit.app "$ZIP"
