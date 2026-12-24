# Ohman on Arch Linux: ohman-bin-no-dkms

One package, and no kernel module in it. Nothing is compiled against a kernel, nothing is
handed to DKMS, and nothing under `/usr/lib/modules-load.d` asks for a module the machine
does not have.

What is left without the module:

| works | does not |
|---|---|
| the fans — curve, Manual, Max, the thermal guard — through the kernel's own `hp-wmi` driver | the performance modes |
| the fan readouts, in RPM | the power and graphics routes |
| the tray, the hotkeys, the OMEN key, what the sensors report | the keyboard lighting |

The stock `hp-wmi` driver has driven the fans since kernel 7.0 (`pwm1_enable`, `pwm1`, and
`pwm2` where the machine has a second fan, in `/sys/devices/platform/hp-wmi/hwmon/`). On an
older kernel that driver has nothing to offer, and Ohman says so rather than showing fan
controls that do nothing. `ohman-probe --check` reports the route a machine takes.

The normal package is `ohman-bin`, the PKGBUILD one level up: upstream's release tarball,
with the module handed to DKMS, and with it everything in the right-hand column. It cannot
stand in for this one — those releases do not carry the hp-wmi fan route — so this builds
the fork's branch from source instead of repacking a tarball, and the two conflict: a
machine has one or the other, and switching is a `pacman -S` and a relogin.

## Building here

```
makepkg -si
```

No `gcc` and no `make` in `makedepends`: there is nothing to compile but the .NET programs.
`git` and `dotnet-sdk` are needed (any SDK that can target net8.0; the 8.0 packs are
restored from NuGet while building). The source is a git clone of the fork's branch, so that
branch must be pushed before this builds anywhere but here. To test against the local clone
instead, point `source` at it:

```
source=("git+file:///home/tommaso/Projects/Ohman#branch=fans-only-hp-wmi-route")
```

After editing the PKGBUILD, refresh the metadata:

```
makepkg --printsrcinfo > .SRCINFO
```

## Publishing to the AUR

```
git clone ssh://aur@aur.archlinux.org/ohman-bin-no-dkms.git
cp PKGBUILD .SRCINFO ohman-bin-no-dkms.install ohman-bin-no-dkms.git/
git -C ohman-bin-no-dkms.git add -A
git -C ohman-bin-no-dkms.git commit -m 'ohman-bin-no-dkms 1.5.1-1'
git -C ohman-bin-no-dkms.git push
```

When the branch merges upstream and a release carries it, this can repack that tarball like
`ohman-bin` does and drop `git` and `dotnet-sdk` from `makedepends`.

## After installing

```
sudo systemctl enable --now ohman-helper
sudo usermod -aG ohman "$USER"     # then log out and back in
```
