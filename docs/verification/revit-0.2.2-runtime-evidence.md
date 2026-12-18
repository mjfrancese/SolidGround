# Revit 2027 runtime evidence for SolidGround 0.2.2

Recorded 2026-12-18. 0.2.2 changes only two Create-dialog behaviors since 0.2.1. Each has a local WPF test in
`tests/SolidGround.Revit.Tests/DialogPlainLanguageTests.cs`.

## Build and method

- Host: Revit 2027.4 (Education), Windows 11. A separate Revit 2026 session on the same machine was left
  untouched.
- Build: the signed release package `SolidGround-Revit2027-v0.2.2.zip`, built from commit `10f5df6` and
  installed with its own `install\install.cmd`. The loaded add-in reported version
  `0.2.2+10f5df6d20fb9b4acfb9dbf9d6a69a0338f5c984`.
- Revit was driven through Windows UI Automation only, on a disposable copy of the default Revit 2027
  imperial template that was never saved.
- Data: the synthetic example-site parcel fixture as the local parcel file. No terrain was created. The
  per-user settings file was backed up first and restored byte for byte afterward.

## Results

| Change | Live result |
| --- | --- |
| Back from the Review step of a bounding box, point and radius, or local polygon returns to the Location step | Passed. A bounding box at the public example site reached "Review, step 3 of 3". Back showed "Location, step 1 of 3" with West longitude still `-93.6045` and no parcel list. Find location went straight back to Review. |
| A parcel that contains the location says so instead of "Nearby distance: 0.0 ft" (#36) | Passed. The synthetic parcel's list item read "SYNTHETIC-PARCELNUMB-001", "Contains the resolved location", "Legal area: 17,235 sq ft". No line read "Nearby distance: 0". Its UI Automation name stayed "Parcel SYNTHETIC-PARCELNUMB-001, contains the location". |

A nearby-tier parcel was not shown live, because the fixture has only a containing parcel. Its unchanged
"Nearby distance: X" line is covered by the local test.
