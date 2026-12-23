# Security policy

## Supported versions

Fixes are committed to the source and ship in the next release. Only the latest
release is covered by this policy; older releases are not updated. Builds from
source, modified builds, and forks are not supported: we cannot verify builds we
did not produce, and they may not match the released code.

Reports are handled on a best-effort basis: there is no fix schedule, and a
report may not lead to a fix. The [license](../LICENSE.txt) governs use of the
software and disclaims warranty and liability.

## Reporting a vulnerability

Do not report security issues publicly. Report a vulnerability through the
[form](https://github.com/bhctec/LaserSnaps/security/advisories/new) under
**Security > Report a vulnerability** on GitHub.

Include the **general.log** file from the program folder and a detailed
description of the problem. Do not attach logs that contain passwords, keys,
personal data, device serial numbers, or full paths.

## Scope

In scope:

- Defects in HID, raw input, or hook handling (including unsafe native interop)
- Privilege escalation, arbitrary file writes, or abuse of persistence at startup
- Unwanted network access or telemetry
- Macro or remapping behavior that exceeds the documented protections

Update checks to `api.github.com` and package downloads from GitHub releases are
expected network access. The updater verifies the package SHA-256 against GitHub's
asset digest; it does not verify a detached publisher signature. Report only
unexpected connections.

Out of scope:

- Online game macros that the README discourages
- Attacks that require physical access or a previously compromised machine
- Third-party drivers not shipped with LaserSnaps

## Conduct

Other topics are subject to the [code of conduct](CODE_OF_CONDUCT.md).
