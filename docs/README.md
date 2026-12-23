<div align="center">
    <img width="5824" height="2912" alt="social-preview" src="https://github.com/user-attachments/assets/43afdd60-a7f6-413d-8b47-81f729ebc21b" />
    <h1>LaserSnaps</h1>
</div>
<br>
LaserSnaps configures the buttons, DPI stages, polling rate, and per-zone
lighting of supported mice. Settings are written directly to device memory
over HID, with no driver or background service.
<br><br>

<div align="center">
<a href="https://github.com/bhctec/LaserSnaps/releases" title="Releases">
        <img src="https://img.shields.io/github/v/release/bhctec/LaserSnaps" alt="GitHub Release" />
        <img src="https://img.shields.io/github/release-date/bhctec/LaserSnaps" alt="GitHub Release Date" />
        <img src="https://img.shields.io/github/downloads/bhctec/LaserSnaps/total?color=%23fff" alt="GitHub Downloads (all assets, all releases)" />
    </a>
    <br>
    <a href="https://github.com/bhctec/LaserSnaps/blob/main/LICENSE.txt" title="Licence">
        <img src="https://img.shields.io/badge/License-PolyForm%20Shield-blue.svg" alt="License" />
    </a>
    <img src="https://img.shields.io/badge/data-local%20only-informational" alt="Data local only" />
    <a href="https://github.com/bhctec.gpg" title="Releases">
        <img src="https://img.shields.io/badge/PGP-signed-brightgreen" alt="PGP Signed" />
    </a>
    <a href="https://github.com/bhctec/LaserSnaps/main/docs/README.md#privacy" title="Privacy - Telemetry none">
        <img src="https://img.shields.io/badge/telemetry-none-brightgreen" alt="Telemetry none" />
    </a>
</div>
<h1></h1>

<div align="center">
<table>
    <tr>
        <th align="center">Home</th>
        <th align="center">Buttons</th>
        <th align="center">Color</th>
    </tr>
    <tr>
        <td align="center">
            <img width="320" alt="home" src="https://github.com/user-attachments/assets/b8e77c4c-54cb-4c2c-ace2-028abc5a4a5d" />
        </td>
        <td align="center">
            <img width="320" alt="buttons" src="https://github.com/user-attachments/assets/3e5861dc-9713-4d64-89eb-7f38bd984162" />
        </td>
        <td align="center">
            <img width="320" alt="color" src="https://github.com/user-attachments/assets/e07af6ff-b62e-4ac2-b491-b96af2407914" />
        </td>
    </tr>
</table>
</div>

## Features

- DPI stages and polling rate
- Button remapping (mouse actions, keyboard keys, Windows shortcuts, media keys, and macros)
- Macros that combine key, mouse, and wait steps and run once, repeatedly, in start and stop mode, or while a button is held
- Lighting color, effect, speed, and brightness per zone
- Device and hardware profiles that can be renamed or reset
- Smart Tracking, asymmetric cut-off, and an adjustable lift distance on supported models
- Calibration for models not listed in `devices.json`

## Languages

The interface is available in 200 languages. See [Languages](LANGUAGES.md) for
the full list, and [CONTRIBUTING](CONTRIBUTING.md#translations) to add or fix a
translation.

## Supported systems

### Tested operating systems (x64 and x86)

- Windows 10 IoT Enterprise LTSC 2021
- Windows 11 IoT Enterprise LTSC 2024
- Windows Server IoT 2025 (Desktop Experience)

### Required runtime

- [.NET Framework 4.8.1](https://dotnet.microsoft.com/download/dotnet-framework/net481) (**Run apps** > **Runtime** > **Offline Installer**)

### Installing the runtime

Windows 11 22H2 and later include .NET Framework 4.8.1. On other versions,
install it from the link above.

## Supported devices

`LaserSnaps/devices.json` defines product IDs (PID). For each defined PID,
LaserSnaps loads a profile and writes its settings to device memory. The
`tested` list contains only models verified on hardware.

```text
Verified on hardware
0084  00B2

Not verified on hardware
0013  0015  0016  001F  0020  0024  0025  0029  002E  002F  0032  0034  0036  0037  0038  0039  003E  003F  0040  0041  0042  0043  0044  0045
0046  0048  004C  004F  0050  0053  0054  0059  005A  005B  005C  005E  0060  0061  0062  0064  0065  0067  0069  006A  006B  006C  006E  006F
0070  0071  0072  0073  0077  0078  007A  007B  007C  007D  0080  0083  0085  0086  0088  008A  008C  008D  008F  0090  0091  0094  0095  0096
0098  0099  009A  009C  009E  009F  00A1  00A3  00A5  00A6  00A7  00A8  00AA  00AB  00AF  00B0  00B4  00B6  00B7  00B8  00B9  00BE  00BF  00C0  00C1
00C2  00C3  00C4  00C5  00C7  00C8  00CB  00CC  00CD  00D0  00D1  00D3  00D4  00D6  00D7  00DA  00DB  00DE  00DF
```

## Sources of device data

The records in `devices.json` were compiled from:

- USB identifiers reported by Windows for connected devices: vendor and product
  ID, interface layout, report descriptor, endpoint sizes, and HID usage pages
- Public HID and USB specifications for report formats and feature reports
- Records submitted by users from the calibration window

To add a model, record the product ID and the capabilities the device reports,
then add a record. The [contributing guide](CONTRIBUTING.md) describes the
record. Report wrong capabilities with the product ID, the device behavior, and
the log from the Settings page.

## Device communication and input

Configuration uses vendor HID feature reports; input is either handled by
firmware or remapped in software with a low-level mouse hook. No driver or
service is installed. Starting with Windows is optional and creates a per-user
scheduled task.

### Overview

| Path           | Direction      | Mechanism                                      |
| -------------- | -------------- | ---------------------------------------------- |
| Configuration  | Host to device | 90-byte vendor feature report                  |
| Onboard input  | Device to host | Native HID input reports from the button table |
| Software input | Host           | Low-level mouse hook and `SendInput`           |

```text
Configuration (host -> device, out of band)
  Settings UI -> MouseProtocol -> HidTransport -> device memory

Input (device -> host)
  firmware: button press -> HID input report -> Windows HID stack
  software: blocked button -> WH_MOUSE_LL hook
            -> configured action -> SendInput
```

Configuration is out-of-band; it does not read or modify input reports.

### Transport and framing

`HidTransport` enumerates interfaces with SetupAPI and `HidD_GetHidGuid`. A
candidate path must contain the vendor and product ID; `HidD_GetAttributes`
confirms both. Strict mode requires vendor usage page `0xFF00` and a feature
report length of 90–512 bytes; a leading report ID is handled when the length
is at least 91 bytes. The device is opened with `CreateFile` for read/write,
with a zero-access fallback if denied. Paths are cached per product ID and
rescanned after a failed transaction. The background DPI monitor uses the
cached path for single-attempt reads; failed reads keep the cache and allow a
discovery rescan at most once every two seconds. An exchange sends a 90-byte
request with `HidD_SetFeature`, waits 8 ms, and reads the reply with
`HidD_GetFeature`.

The frame layout is:

| Byte | Meaning                               |
| ---- | ------------------------------------- |
| 0    | Reply status; a request writes `0x00` |
| 1    | Transaction or target ID (`tid`)      |
| 2–3  | Must be `0x00` in a valid reply       |
| 4    | Reserved                              |
| 5    | Argument count, 0–80                  |
| 6    | Command class                         |
| 7    | Command ID                            |
| 8–87 | Arguments, 80 bytes                   |
| 88   | XOR checksum of bytes 2–87            |
| 89   | Padding                               |

A reply is accepted only if it echoes the transaction ID, class, and command
ID, bytes 2–3 are zero, and the checksum matches. Byte 0 is the status.

### Transactions

| Status | Meaning     | Behavior                         |
| ------ | ----------- | -------------------------------- |
| `0x01` | Busy        | Retry                            |
| `0x02` | Accepted    | Read the arguments               |
| `0x04` | Timed out   | Retry                            |
| `0x05` | Unsupported | Try another interface or variant |

A transaction is attempted up to six times. Busy and timeout replies are retried
after a short, increasing delay capped at 80 ms. Strict vendor interfaces are
tried first, then relaxed interfaces; the successful path is cached. The DPI
monitor bypasses these retries and path discovery with a single-attempt cached
read.

### Command map

| Class          | Command         | Operation                                    |
| -------------- | --------------- | -------------------------------------------- |
| `0x00`         | `0x81`          | Handshake and firmware revision              |
| `0x00`         | `0x05` / `0x85` | Polling rate write/read, version 1           |
| `0x00`         | `0x40` / `0xC0` | Polling rate write/read, version 2           |
| `0x02`         | `0x0C` / `0x8C` | Button function write/read                   |
| `0x03`, `0x0F` | various         | Lighting color, effect, and brightness steps |
| `0x04`         | `0x05` / `0x85` | DPI write/read                               |
| `0x04`         | `0x06` / `0x86` | DPI stage table write/read                   |
| `0x05`         | `0x81`          | Active button profile                        |
| `0x07`         | `0x80` / `0x84` | Battery level and charging state             |

DPI stages use at most five seven-byte slots; the active stage is one-based.
Button functions use profiles 1–5, a category, and up to five data bytes.
`DeviceSpecs.CanWrite` and `DeviceSpecs.CanWriteLighting` gate writes;
read-only PIDs still enumerate and report state.

### How button actions are applied

| Path     | Runs in       | How the action is applied                                                          |
| -------- | ------------- | ---------------------------------------------------------------------------------- |
| Firmware | Device memory | The button table is written to the device; the firmware emits the native HID usage |
| Software | Windows       | A low-level mouse hook intercepts the button and `SendInput` produces the action   |

Firmware actions persist across restarts and work while LaserSnaps is closed.
Software remapping is limited to hookable buttons such as the middle button
and X1/X2. The hook runs only while at least one button is blocked; it ignores
`LLMHF_INJECTED`, returns non-zero to swallow the original button, and triggers
the configured action. Repeat presses faster than 25 ms are filtered; a
stuck-button guard expires after 1500 ms.

A hookable button mapped to a DPI action keeps the factory firmware action;
the DPI change is handled in software to avoid double handling.

```text
button press
  firmware action?
    yes -> HID input report -> Windows input stack
    no  -> WH_MOUSE_LL hook -> configured action -> SendInput
           -> Windows input stack
```

Synthetic macro input carries `dwExtraInfo = 0x4C534E50` (`LSNP`); the hook
ignores it, so a remapped button cannot trigger itself. Other software can use
this marker to distinguish injected input from physical input. See
[Macros and online games](#macros-and-online-games) and
[Known limitations](#known-limitations).

Calibration uses `RawInputCapture`, which registers a message-only window with
`RIDEV_INPUTSINK` for mouse and keyboard usage pages. It decodes `WM_INPUT`
reports and exposes the pressed physical button index without remapping input.

### Source map

| File                                                                          | Responsibility                                       |
| ----------------------------------------------------------------------------- | ---------------------------------------------------- |
| [`HidTransport.cs`](../LaserSnaps/Services/Device/HidTransport.cs)            | HID enumeration, open, and feature-report exchange   |
| [`ProtocolFrame.cs`](../LaserSnaps/Services/Device/ProtocolFrame.cs)          | 90-byte frame, checksum, and reply status            |
| [`MouseProtocol.cs`](../LaserSnaps/Services/Device/MouseProtocol.cs)          | DPI, polling, button, lighting, and battery commands |
| [`DeviceSpecs.cs`](../LaserSnaps/Services/Device/DeviceSpecs.cs)              | Per-PID capabilities and write gates                 |
| [`devices.json`](../LaserSnaps/devices.json)                                  | Product records, target ID, and feature flags        |
| [`ButtonRemapService.cs`](../LaserSnaps/Services/Input/ButtonRemapService.cs) | Low-level mouse hook and button events               |
| [`MouseMacros.cs`](../LaserSnaps/Services/Input/MouseMacros.cs)               | `SendInput` playback, `LSNP` marker, and limits      |
| [`KeyboardHid.cs`](../LaserSnaps/Services/Input/KeyboardHid.cs)               | Keyboard action to HID usage mapping                 |
| [`RawInputCapture.cs`](../LaserSnaps/Services/Device/RawInputCapture.cs)      | Calibration raw-input capture                        |

## Building

Building requires Visual Studio 2022 version 17.13 or later (Visual Studio 2026
is also supported), with the **.NET desktop development** workload and the
**.NET Framework 4.8.1 targeting pack** installed. The solution uses the
`.slnx` format, which earlier Visual Studio versions cannot open.

Build the project in Visual Studio with `LaserSnaps.slnx`, or from the repository
root:

```powershell
msbuild .\LaserSnaps\LaserSnaps.csproj /t:Build /p:Configuration=Release
```

## Privacy

LaserSnaps requires no account; settings, profiles, and diagnostic logs remain
on the local machine.

The diagnostic log contains device and operating system information; the
username, computer name, and profile path are redacted automatically. Language
and account information is not recorded.

The update check contacts GitHub for the latest release and sends no user data.

### Log sharing

The log is sent only when you submit it. Report bugs and suggestions on the
[Issues page](https://github.com/bhctec/LaserSnaps/issues); do not report
security issues publicly, and follow the [security policy](SECURITY.md).

Choose **Create log** in **Settings > About** to save `general.log` in the
program folder. Attach it to the issue with the version, Windows build, affected
product ID, and the expected and actual behavior.

## Updates

LaserSnaps installs updates from the project's GitHub releases. Only a published
stable release with a higher version is used, and installation starts after the
user confirms it.

The package is discovered from the release assets without relying on a fixed file
name. Its SHA-256 is verified against the asset digest reported by the GitHub API;
if a `SHA256SUMS*` asset is present it is cross-checked as well. The updater does
not verify detached publisher signatures; release assets may be PGP-signed
separately for manual verification. The executable is currently not
Authenticode-signed, so Windows SmartScreen may warn on first launch.

Only `LaserSnaps.exe`, `LICENSE.txt`, `NOTICE.txt`, and `Languages/*.json` are
extracted; `settings/` and `general.log` are kept.

Files are written next to the running executable. `LaserSnaps.exe` is renamed to
`LaserSnaps.exe.old`, the new files are copied, and the previous files are
removed on the next start.

Releases are built by `release.yml` from a `v*` tag and contain a portable zip and
`SHA256SUMS.txt`. No signing key or repository secret is required.

## Known limitations

LaserSnaps does not request administrator rights and runs at the `asInvoker`
level. Windows UIPI (User Interface Privilege Isolation) prevents a normally
privileged process from sending input to administrator windows with `SendInput`.
While such a window is active, macros and button assignments remain silently
inactive; LaserSnaps does not detect this state or show a warning.

Modular side plates are exposed as the 12-button layout; buttons that are not
present on the installed plate have no effect.

## Macros and online games

Macros send synthetic keyboard and mouse input with `SendInput`; because Windows
marks this input as injected, games and anti-cheat software can distinguish it
from physical input. LaserSnaps does not inject code into other processes, read
game memory, scan running games, or hide its input; it contains no anti-cheat
evasion methods such as randomization, jitter, or process hiding, and the binary
is neither packed nor obfuscated. Every event carries the `LSNP` marker in
`dwExtraInfo`.

Many games prohibit macros that turn one key into several actions, whether or
not they detect the tool. Mapping one key to one action is usually not treated
as a macro. Check the game's rules before use; you are responsible for following
them.

Each macro step waits at least 30 ms. Repeat mode runs a macro at most 10 times,
and once/repeat playback is capped at 5 minutes. Start/stop macros run until
they are stopped; while-held macros stop as soon as the button is released.

Macros that start and stop, and macros that run while a button is held, show the
same notification as DPI changes, using the notification duration and position
from Settings. Once and repeat macros finish on their own and do not show it.

## Credits

Background photo for the social preview by <a href="https://unsplash.com/@cbarbalis?utm_source=unsplash&amp;utm_medium=referral&amp;utm_content=creditCopyText">Chris Barbalis</a> on <a href="https://unsplash.com/photos/green-grass-field-under-blue-sky--nYBR0LFTvQ?utm_source=unsplash&amp;utm_medium=referral&amp;utm_content=creditCopyText">Unsplash</a>

## License

LaserSnaps is distributed under the
[PolyForm Shield License 1.0.0](../LICENSE.txt). This is a source-available
license, not an OSI-approved open-source license.

LaserSnaps is not affiliated with the manufacturer of any supported device.
