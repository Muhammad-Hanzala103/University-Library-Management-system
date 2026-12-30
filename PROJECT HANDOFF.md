# Project Handoff: Ilm-o-Kutub System

This document provides a comprehensive overview of the architecture, structure, implementation status, and next steps for the .NET 11 WPF Ilm-o-Kutub System.

The visible product rename is complete. Internal `KicsitLibrary.*` project/namespace names and `KicsitLibrary.db` remain unchanged for compatibility.

---

## 1. Solution Architecture & Project Structure

The project follows a clean architectural layout separating Core domain entities, Data access layers, Business services, and the WPF desktop view components.

```mermaid
graph TD
    Desktop[KicsitLibrary.Desktop] --> Services[KicsitLibrary.Services]
    Desktop --> Core[KicsitLibrary.Core]
    Services --> Data[KicsitLibrary.Data]
    Services --> Core
    Data --> Core
    Reports[KicsitLibrary.Reports] --> Core
    Tests[KicsitLibrary.Tests] --> Core
    Tests --> Services
```

### Projects in the Solution:
1. **`KicsitLibrary.Core`**: Contain domain entities (`BookMaster`, `BookCopy`, `Student`, `FacultyStaff`, `Fine`, `IssueRecord`, `Reservation`, `SystemSettings`, etc.), common enums (stored under `/Enums/`), and service interfaces (defined in `/Interfaces/`).
2. **`KicsitLibrary.Data`**: The repository and data persistence layer. Built on EF Core with SQLite support. Contains `KicsitLibraryDbContext.cs` and generic `Repository<T>` implementations. Includes `DbSeeder.cs` for database schema initial setup and data seeding.
3. **`KicsitLibrary.Services`**: Business logic implementations including:
   - `AuthenticationService` (Authentication, password hashing, and audit log generation)
   - `DashboardService` (Aggregated statistics for library analytics)
   - `CatalogService` (Advanced book metadata, physical copies management, shelf locations, and auto-accession sequencing)
   - `ConsumerService` (Student and Faculty directories, CNIC validations, and digital library card vector outputs)
   - `CirculationService` (Check-outs, returns condition check, late calculations, and fine waived/paid collection operations)
4. **`KicsitLibrary.Reports`**: Data-first report contracts, sixteen providers, and CSV, Excel, and PDF exporters.
5. **`KicsitLibrary.Tests`**: Real xUnit test suite using isolated temporary SQLite databases. See `README.md` for the current results.
6. **`KicsitLibrary.Desktop`**: The WPF Shell project. Operates on the MVVM pattern utilizing the `CommunityToolkit.Mvvm` framework. Includes custom XAML style sheets, vector barcodes, and QR image helper classes.

---

## 2. Implemented Modules
- **Authentication**: Fully functional login panel with robust hashed passwords. Uses a secure fallback seeder for default accounts (`admin` / Provided privately during supervised demo). Includes account requests, two factor codes, password reset and roles.
- **Library Catalog**: Comprehensive book catalog, details forms, physical copy management, shelf mapping, and sequence-based auto-accession.
- **Consumer Management**: Complete registration screens for Students, Faculty/Staff, and Visiting inspectors. Supports vector Code-39 barcodes and QR codes for Digital Library Cards.
- **Circulation Management**: Material check-out validations, returned book physical condition processing, automated fine calculations, payment collections, and waivers.
- **Overdue, Notifications, and Scheduler**: Deterministic overdue processing, notification records, background SMTP delivery, and a disabled-by-default hosted scheduler.
- **Reports and Clearance**: Sixteen reports, physical exports, student/faculty clearance checks, and branded PDF certificates.
- **Reservations, Audit, and Inventory**: Complete reservation lifecycle, activity/audit workflows, inventory management, and physical stock verification.
- **Backup and Restore**: Verified online SQLite backups and restart-staged, rollback-protected local restores.
- **Branding and UI**: Ilm-o-Kutub System visible branding, professional management palette, concise navigation labels, and a session-only helpful-hints toggle.

---

## 3. Pending Work
- **Real Windows check**: Fonts, icons, printing, encryption and the reset link.
- **Several computers**: Needs a database server, a tested provider and a new backup method.
- **Wishes**: Print layout for library cards, holidays for fines, online catalog.

---

## 4. Known Risks & Considerations
- **No EF Migrations**: The schema is created with `EnsureCreatedAsync()` and extended by `SqliteSchemaSynchronizer`, which only adds.
- **One computer**: SQLite with a lock for one running copy.
- **UI automation**: Services are covered by tests. Windows and ViewModels are not.
- **Internal naming**: `KicsitLibrary.*` identifiers remain intentionally stable despite the visible product rename.
