Name: tributarygit
Version: %_version
Release: 1
Summary: Git client that understands Mendix apps
License: MIT
URL: https://github.com/Mendix-Sims/TributaryGit
Source: https://github.com/Mendix-Sims/TributaryGit/archive/refs/tags/v%_version.tar.gz
Requires: libX11.so.6()(%{__isa_bits}bit)
Requires: libSM.so.6()(%{__isa_bits}bit)
Requires: libicu
Requires: xdg-utils

%define _build_id_links none

%description
Free, open-source Git client with Mendix model awareness. Based on SourceGit.

%install
mkdir -p %{buildroot}/opt/tributarygit
mkdir -p %{buildroot}/%{_bindir}
mkdir -p %{buildroot}/usr/share/applications
mkdir -p %{buildroot}/usr/share/icons
cp -f %{_topdir}/../../TributaryGit/* %{buildroot}/opt/tributarygit/
ln -rsf %{buildroot}/opt/tributarygit/tributarygit %{buildroot}/%{_bindir}
cp -r %{_topdir}/../_common/applications %{buildroot}/%{_datadir}
cp -r %{_topdir}/../_common/icons %{buildroot}/%{_datadir}
chmod 755 %{buildroot}/%{_datadir}/applications/tributarygit.desktop

%files
%dir /opt/tributarygit/
/opt/tributarygit/*
/usr/share/applications/tributarygit.desktop
/usr/share/icons/*
%{_bindir}/tributarygit

%changelog
# skip
