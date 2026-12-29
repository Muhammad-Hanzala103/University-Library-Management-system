# Ilm o Kutub System
## Advanced University Library Management System

* **Course**: Advanced Visual Programming Lab
* **Submitted to**: Sir Uzair
* **Institution**: Dr A Q Khan Institute of Computer Sciences and Information Technology (KICSIT)
* **Group Members**:
  * Muhammad Hanzala (Roll No: 232201020)
  * Muhammad Umar (Roll No: 232201008)
  * Muhammad Umair (Roll No: 232201007)

---

## 1. Project Overview
**Ilm o Kutub System** is a professional-grade, university-tailored Desktop Library Operations and Administration System. Built using .NET 11 WPF under strict MVVM design patterns, it is designed to manage high-volume campus cataloging, student/faculty circulation, clearance certifications, local secure backup/restore operations, multi-instance lock protections, and extensive administrative reporting.

## 2. Problem Statement
Many university libraries rely on legacy, uncoordinated systems or manual record-keeping. These processes lead to:
* High rates of unreturned materials and uncollected fines.
* Data corruption due to concurrent program access or improper shutdowns.
* Severe operational bottlenecks during semester-end student/faculty library clearance.
* Lack of offline-resilient local database backup and validation procedures.
* Fragmented reporting for catalogs, active circulation, and student financial obligations.

## 3. Existing University Library Limitations
* **Weak Circulation Validation**: Systems allow books to be issued to students with massive outstanding fines or duplicate holds.
* **Vulnerable Database Files**: SQLite database writes lack ownership checks, leading to corruption when multiple instances run simultaneously.
* **Inefficient Clearance Auditing**: Academic offices manually coordinate library clearance, delaying degree processing.
* **Unreliable Backups**: Basic file copies do not verify SQLite transaction logs (`-wal` or `-shm` files) or run integrity checks before archiving.

## 4. Proposed Solution
**Ilm o Kutub System** provides a unified WPF desktop application backed by a thread-safe, local SQLite database provider. It integrates rigid check-out limits, automated fine calculation, staged database restores with startup verification, strict single-instance mutex locks, dynamic clearance checklists, and dynamic report exports.

## 5. Key Features
* **Splash Screen Startup Polish**: Professional borderless launch screen displaying dynamic assembly versioning and service initialization status.
* **Unified Cataloging**: Comprehensive master titles, accession number copy tracking, rack/shelf location logging, and category hierarchies.
* **Robust Circulation**: Check-out checking, fine waivers, Pay Now/Later, and soft-delete archive logs.
* **Deterministic Overdue Scanning**: Periodic background scanner with database lock-retry handling.
* **Academic Clearance Workflow**: Multi-point clearance check, remarks tracking, and secure PDF certificate exports.
* **Local SQLite Backup & Restore**: Safe online SQLite API backups, SHA-256 integrity verification, ZIP compression, and staged startup replacement with automatic recovery/rollback.
* **Cross-Process Ownership Lock**: Mutex-guarded database and folder operations preventing data races across multiple app instances.
* **Managed Document Upload**: Signature-verified local document vaults protecting official university policies.

## 6. Technology Stack
* **Framework**: .NET 11 WPF (Windows Desktop Application)
* **Language**: C# 15
* **MVVM Engine**: `CommunityToolkit.Mvvm` (using source generators for properties/commands)
* **ORM**: Entity Framework Core 11 (SQLite Provider)
* **Office Integration**: `ClosedXML` (for Excel generation)
* **SMTP Transport**: `MailKit` (for email notifications)

## 7. Architecture
The project is structured as a clean 6-project C# solution:
* `KicsitLibrary.Core`: Domain models, enums, interfaces, and branding tokens.
* `KicsitLibrary.Data`: EF Core DbContext, repositories, seeder, and compatibility initializers.
* `KicsitLibrary.Services`: Business services, scheduler, document handling, and backup/restore logic.
* `KicsitLibrary.Reports`: Provider implementations, CSV, Excel, and PDF exporters.
* `KicsitLibrary.Desktop`: WPF UI views, ViewModels, and app settings.
* `KicsitLibrary.Tests`: Isolated xUnit integration tests.

## 8. Modules
* **Dashboard**: Overdue loans, unpaid fines, held copies, catalog and member totals.
* **Book Catalog**: Titles, authors, publishers, departments, categories and physical copies, with optional lookup by ISBN. Authors that were entered twice can be merged.
* **Racks and Shelves**: Places of each library, created for many racks at once and shown when material is issued.
* **Barcode Labels**: Code 39 labels for A4 sticker sheets and label printers.
* **Import from Excel**: Books, students, faculty and staff from Excel or CSV, checked before anything is saved.
* **Issue and Receive Material**: Eligibility check, loans, renewals, returns, fines and slips. Students and faculty have their own loan period.
* **Reservations**: Waiting queue, copies held for pickup and pickup emails.
* **Overdue Reminders, Fines and Notifications**: Reminders, payments, waivers and receipts, and the delivery state of every email.
* **Members**: Students with frozen and left status and semester promotion, faculty and staff, visitors, visitor feedback and library clearance with a PDF certificate.
* **Management**: Inventory, stock verification, audit records, documents, reports and activity logs.
* **System**: Settings, users and approvals, backup and restore.

## 9. Database and Runtime Storage
The database is one local SQLite file, `KicsitLibrary.db`, beside the program. If the program folder cannot be written, a new installation keeps it in `%LOCALAPPDATA%\Ilm-o-Kutub System`. Databases of earlier versions are upgraded at startup after a copy was saved.

## 10. Security and Authorization
* **Passwords**: Stored as PBKDF2 hashes. One time codes and reset codes are hashed as well and expire.
* **Sign in**: Lockout after repeated wrong passwords, optional two factor codes by email, and optional Microsoft or Google sign in for approved accounts.
* **Account requests**: Every request waits for an administrator, who also assigns the role.
* **Roles**: Super Admin, Admin, Librarian, Assistant, Auditor, Viewer and member accounts see only the pages they may use, and the services check the permission again.
* **Secrets**: SMTP and service passwords are encrypted with Windows DPAPI and are masked in the application, exports and logs.
* **Built in accounts**: Created at the first start. Each asks for a new password at the first sign in, and unused ones are closed automatically.

## 11. Backup and Restore
* **Online Backups**: Uses the SQLite native backup API, capturing active transaction snapshots safely.
* **Verification**: Computes SHA-256 hashes and runs `PRAGMA integrity_check`.
* **Staged Restore**: A database restore stages the candidate file, writes sidecar metadata, and prompts the user to restart, applying the changes before EF Core boots.

## 12. Reports and Analytics
Generates 17 distinct administrative reports:
* Output formats include raw CSV, styled Excel (via ClosedXML), and lightweight PDF files.
* Files default to timestamped, non-overwriting locations under the user's `Documents` folder.

## 13. Splash Screen and UI Polish
* Light and dark theme for the whole application. The sun or moon button on the sign in screen and in the top bar switches it. The choice is kept for the Windows user; without a choice the Windows setting decides.
* Loading, sign in and sign up screens with the logo, the Urdu name and a book shelf.
* The loading screen shows what the application is doing: runtime paths, a pending restore and the database.

## 14. Testing Summary
* **Automated tests**: 479, each with its own temporary database.
* **Linux**: 447 pass. Eight depend on file locks and path rules of Windows.
* **Wine**: 454 pass. One needs PowerShell and passes on Linux with PowerShell 7.
* **Real Windows**: Not run yet for this version.

## 15. Build and Run Instructions
To restore, compile, and run the project locally:
```powershell
# Restore dependencies
dotnet restore KicsitLibrary.slnx

# Compile the solution
dotnet build KicsitLibrary.slnx

# Execute unit tests
dotnet test --solution KicsitLibrary.slnx

# Run the WPF Application
dotnet run --project KicsitLibrary.Desktop
```

## 16. Deployment and Packaging
`scripts/deployment_smoke_test.ps1 -SelfContained -Zip` creates a ZIP file that runs without installing .NET. See `INSTALLATION GUIDE.md`.

## 17. Screenshots Placeholder Section
Place local screenshots in this directory with the following naming:
* `docs/screenshots/splash_screen.png` - Centered borderless loading window
* `docs/screenshots/login_screen.png` - Secure credentials window
* `docs/screenshots/dashboard.png` - Live statistics overview
* `docs/screenshots/catalog.png` - Author/publisher and master copy grids
* `docs/screenshots/clearance.png` - Clearance approval screen and PDF certificate

## 18. Demo Checklist
* [ ] **Splash Window**: Confirm loading statuses update smoothly before login.
* [ ] **Login Screen**: Sign in using demo credentials (provided privately — see `DbSeeder.cs`).
* [ ] **Dashboard**: Verify totals match active DB rows.
* [ ] **Circulation Test**: Issue a catalog copy, verify overdue reminder tracking.
* [ ] **Clearance Check**: Verify clearance check blocks members with unresolved checkouts or outstanding fines.
* [ ] **Backup Creation**: Create a manual backup and verify the integrity checks pass.

## 19. Known Limitations
* The application works on one computer at a time.
* All data is local. There is no cloud sync.
* The program is not signed and has no installer.
* The full list is in `KNOWN ISSUES.md`.

## 20. Future Enhancements
* Use on several computers with a database server.
* Print layout for library cards.
* Holidays that do not count for fines.
* Online catalog for students.

## 21. Team Members
* Muhammad Hanzala (232201020)
* Muhammad Umar (232201008)
* Muhammad Umair (232201007)

## 22. License or Academic Use Note
This project has been developed as part of academic coursework for the Advanced Visual Programming Lab at KICSIT. All rights reserved.
