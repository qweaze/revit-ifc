# Revit IFC 2025 fork

Source baseline: Autodesk revit-ifc tag `IFC_v25.4.40`, commit
`0ecee2f3523c7295279fe68609c36dcd15c65675`, https://github.com/Autodesk/revit-ifc.
License: `LICENSE.rtf` and copyright/license headers in source files.

This is a vendored source snapshot with ezBimOne adaptations for Revit 2025:
batch configuration, distinct exporter server, federated links and same-building
placement. Incremental export is not implemented for 2025; a full export is used.
For `R25`, `DirectoryUtil.IFCSchemaLocation` falls back to the installed Revit
`IFC` directory; the add-in's private assembly directory does not contain XSDs.
The source is compiled by `source/ezBimIfc.*` rather than the Autodesk solution.
Original 2022–2024 submodules remain independent. Check source diffs against the
exact Autodesk baseline before applying future exporter updates.
