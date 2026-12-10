# Antivirus warnings

Some antivirus programs flag `ER-Multi-Tool.exe`. This is a false positive, but it is not a mistake on the antivirus's part in the usual sense: the tool does exactly the things that heuristic scanners are built to catch.

## Why it gets flagged

To unlock the frame rate and apply the other patches, the tool:

* runs as administrator (`requireAdministrator` in `app.manifest`),
* opens another process (`eldenring.exe`) with read and write access,
* searches that process's memory for byte patterns,
* allocates memory inside it (`VirtualAllocEx`) and writes code there (`WriteProcessMemory`), which is how code caves for FOV and game speed work,
* briefly suspends the game process (`NtSuspendProcess`) while patching.

That is the same set of Windows calls that game trainers, cheats and some malware use. Heuristic and machine-learning detections, usually with names containing `Generic`, `Heur`, `ML`, `Wacatac`, `Kepavll` or `HackTool`/`RiskTool`, react to this combination. None of it can be removed without removing the features.

The exe is also unsigned and every release is a brand new file, so reputation-based scanners (SmartScreen, Norton/Avast/AVG "reputation" detections) have never seen it before.

## What the build already does to keep detections down

* No packing, compression or obfuscation. The exe is a plain .NET Framework assembly that any decompiler can read, which is what scanners prefer.
* Built by GitHub Actions from the public source, with a SHA-256 checksum attached to each release.
* Full version information: product, company, description, copyright and file version are filled in, and the manifest carries the same version.

## If your antivirus flags it

1. Check the file is the real one: compare `Get-FileHash ER-Multi-Tool.exe` with the `.sha256` file on the release page.
2. Optionally upload it to [VirusTotal](https://www.virustotal.com/) to see which engines flag it and under what name.
3. Add an exclusion for the exe (or its folder) in your antivirus.
4. Report it as a false positive (below). Each accepted report usually clears that version for everyone using that antivirus, but a new release can be flagged again.

## Reporting a false positive

Upload the exe from the release and say it is an open-source Elden Ring FPS unlocker that patches the game's memory, with a link to this repository.

| Antivirus | Where to report |
| --- | --- |
| Microsoft Defender | <https://www.microsoft.com/en-us/wdsi/filesubmission> (choose "Software developer" if you are the publisher, otherwise "Home customer", and "Incorrectly detected as malware") |
| Avast / AVG | <https://www.avast.com/false-positive-file-form.php> |
| Norton | <https://submit.norton.com/> |
| Kaspersky | <https://opentip.kaspersky.com/> |
| Bitdefender | <https://www.bitdefender.com/submit> |
| Malwarebytes | <https://forums.malwarebytes.com/forum/122-false-positives/> |

For any other engine that VirusTotal shows, VirusTotal keeps a [list of false-positive contacts](https://docs.virustotal.com/docs/false-positive-contacts) for every vendor. Vendors move these pages from time to time, so that list is the place to look if a link above is dead.

## What would help further

Code signing is the one change that makes a lasting difference, because detections and SmartScreen reputation then build up for the publisher instead of starting over for each file. Options:

* [Azure Artifact Signing](https://azure.microsoft.com/en-us/products/artifact-signing) (formerly Trusted Signing): a paid monthly subscription; identity validation is required and availability for individuals depends on country.
* [SignPath Foundation](https://signpath.org/): free signing for open-source projects that meet its terms. A game memory patcher may not qualify, so check the terms first.
* A standard (OV) code signing certificate from a certificate authority, which now has to live on a hardware token or cloud HSM.

Even signed, heuristic detections of the memory patching itself can still happen.
