# Contributing

We accept bug reports, device data, translations, and code. Start code
contributions with an issue. All project spaces follow the
[code of conduct](CODE_OF_CONDUCT.md).

## Bug reports

A bug report must include the **general.log** diagnostic log from the program
folder; the [README](README.md) describes its fields. Do not include personal
data or credentials in issues or pull requests.

## Building

Windows 10/11, .NET Framework 4.8.1, and Visual Studio with the .NET desktop
workload are required. Run these commands from the repository root:

```powershell
msbuild .\LaserSnaps\LaserSnaps.csproj /t:Build /p:Configuration=Release /p:TreatWarningsAsErrors=true
msbuild .\LaserSnaps\LaserSnaps.csproj /t:Build /p:Configuration=Debug
```

Formatting follows the rules in `.editorconfig`.

## Code rules

- Keep each pull request focused on one change; submit refactors and fixes
  separately.
- Visual changes that reduce performance or alter the user experience are out of
  scope.
- Follow the style of the surrounding code; do not add dependencies.
- Do not add comments.
- Add every user-facing string to the `BuiltIn` English defaults in
  `LaserSnaps/Services/LanguageService.cs` and to the
  `LaserSnaps/Languages/_master.json` template first.
- Write log lines in English with `GetLog`/`FormatLog`; do not add them to
  translation keys.
- Identify devices by product ID; do not use brand or model names in code,
  interface strings, or documentation.

## Translations

- Use a 2–8 character BCP-47 tag for language files (for example `de`, `pt-BR`,
  `zh-Hans`).
- Preserve the key set, placeholders, and line endings of
  `LaserSnaps/Languages/_master.json` exactly.
- `lang.name` is the English name shown in settings.
- Follow the grammar of the target language and use a formal, neutral tone; do
  not use slang or colloquial expressions.
- Report a missing language or incorrect data in an issue.

## Device data

- Add new product IDs to `LaserSnaps/devices.json` and explain the source in the
  pull request.
- Add a PID to the `tested` list only after verifying it on physical hardware;
  leave unverified capabilities out.

## Releases

- Tag a release as `v<major>.<minor>.<patch>`.
- Set `AssemblyVersion` and `AssemblyFileVersion` in
  `LaserSnaps/Properties/AssemblyInfo.cs` to the tag version before pushing the
  tag; the release workflow rejects tags that do not match.
- The release workflow builds `LaserSnaps-<version>-portable.zip` and
  `SHA256SUMS.txt`, and opens a draft release. The updater selects the package
  from whatever assets accompany the release, so the file name may change.
- The updater validates the package against the SHA-256 digest reported by the
  GitHub API and, when present, `SHA256SUMS.txt`. Detached signatures are not
  used, and the release workflow requires no signing secret.
- Publish the draft before the update check can see it; draft and prerelease
  versions are ignored.

## Pull requests

In the pull request, explain the problem, the change, and how you tested it.
Changes that exceed the scope of the issue may be rejected.

## License

Contributions are accepted under the
[PolyForm Shield License 1.0.0](../LICENSE.txt). By submitting a pull request,
you confirm that you wrote the contribution or have the right to submit it, and
that you copied no code from an incompatibly licensed project.
