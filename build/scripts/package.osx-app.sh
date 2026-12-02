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
codesign --force --deep --sign - TributaryGit.app
codesign --verify --deep --strict --verbose=2 TributaryGit.app

zip "tributarygit_$VERSION.$RUNTIME.zip" -r TributaryGit.app
