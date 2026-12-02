#!/usr/bin/env bash

set -euo pipefail

# ICU versions to support (Debian has no virtual package, must list all)
# Format: array of version numbers
ICU_VERSIONS=( 78 77 76 74 72 71 70 69 68 67 66 65 63 )

arch=
appimage_arch=
target=
case "$RUNTIME" in
    linux-x64)
        arch=amd64
        appimage_arch=x86_64
        target=x86_64;;
    linux-arm64)
        arch=arm64
        appimage_arch=arm_aarch64
        target=aarch64;;
    *)
        echo "Unknown runtime $RUNTIME"
        exit 1;;
esac

APPIMAGETOOL_URL=https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage

cd build

if [[ ! -f "appimagetool" ]]; then
    curl --fail -o appimagetool -L "$APPIMAGETOOL_URL"
    chmod +x appimagetool
fi

rm -f TributaryGit/{*.dbg,*.pdb}
chmod 755 -R TributaryGit

mkdir -p TributaryGit.AppDir/opt TributaryGit.AppDir/usr/share/{metainfo,applications}

cp -r TributaryGit TributaryGit.AppDir/opt/tributarygit
desktop-file-install resources/_common/applications/tributarygit.desktop --dir TributaryGit.AppDir/usr/share/applications \
    --set-icon com.tributarygit.TributaryGit --set-key=Exec --set-value=AppRun
mv TributaryGit.AppDir/usr/share/applications/{tributarygit,com.tributarygit.TributaryGit}.desktop
cp resources/_common/icons/tributarygit.png TributaryGit.AppDir/com.tributarygit.TributaryGit.png
ln -rsf TributaryGit.AppDir/opt/tributarygit/tributarygit TributaryGit.AppDir/AppRun
ln -rsf TributaryGit.AppDir/usr/share/applications/com.tributarygit.TributaryGit.desktop TributaryGit.AppDir
cp resources/appimage/tributarygit.appdata.xml TributaryGit.AppDir/usr/share/metainfo/com.tributarygit.TributaryGit.appdata.xml

ARCH="$appimage_arch" ./appimagetool -v \
    -u "gh-releases-zsync|Mendix-Sims|TributaryGit|latest|tributarygit-*.linux.$arch.AppImage.zsync" \
    TributaryGit.AppDir "tributarygit-$VERSION.linux.$arch.AppImage"

mkdir -p resources/deb/opt/tributarygit resources/deb/usr/bin resources/deb/usr/share/{applications,icons}
cp -f TributaryGit/* resources/deb/opt/tributarygit
ln -rsf resources/deb/opt/tributarygit/tributarygit resources/deb/usr/bin
cp -r resources/_common/applications resources/deb/usr/share
cp -r resources/_common/icons resources/deb/usr/share

# Calculate installed size in KB
installed_size=$(du -sk resources/deb | cut -f1)

# Generate ICU dependencies string for Debian
# Debian lacks libicu virtual package, must list all versions with OR operator
icu_deps="libicu"
for v in "${ICU_VERSIONS[@]}"; do
    icu_deps+=" | libicu$v"
done

# Update the control file (replace placeholder, not whole Depends line)
sed -i -e "s/^Version:.*/Version: $VERSION/" \
    -e "s/^Architecture:.*/Architecture: $arch/" \
    -e "s/^Installed-Size:.*/Installed-Size: $installed_size/" \
    -e "s/@ICU_DEPS@/$icu_deps/" \
    resources/deb/DEBIAN/control

# Build deb package with gzip compression
dpkg-deb -Zgzip --root-owner-group --build resources/deb "tributarygit_$VERSION-1_$arch.deb"

rpmbuild -bb --target="$target" resources/rpm/SPECS/build.spec --define "_topdir $(pwd)/resources/rpm" --define "_version $VERSION"
mv "resources/rpm/RPMS/$target/tributarygit-$VERSION-1.$target.rpm" ./
