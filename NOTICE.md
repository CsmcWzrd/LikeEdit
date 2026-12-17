# Source and dependency notice

LikeEdit Notepad uses LikeEdit C#, a managed port of the user's LikeEdit editor behavior, based on inspection of the supplied Windows 1.0.0 and Unix 1.1.0 source archives. The package contains new C# implementations rather than a native library wrapper. No original C source or third-party editor library is redistributed in this package.

The application references the Microsoft .NET and Windows Desktop frameworks supplied by the build/runtime installation. It has no PackageReference dependencies. No new open-source license is selected on the owner's behalf by this package; apply your chosen project license before distributing it under that license.

See docs/SOURCE-PROVENANCE.json for the verified managed baseline and docs/PORTING.md for the earlier native-to-managed feature mapping. This package adds a standalone Windows Notepad-style application and extends the reusable library with standard typing and ASCII/Unicode file formats.
