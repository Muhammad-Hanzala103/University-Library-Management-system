# Release Notes - Ilm o Kutub System

## Next Version (not released)

* **New**: Loan renewal, import from Excel or CSV, barcode labels, account requests with approval, two factor sign in, password reset by email, visitor feedback, stock verification rules for loaned copies.
* **New from the librarian meeting**: Racks and shelves with bulk creation, editing of copies, frozen and left students, semester promotion, merging of authors, main categories, literature types, unique titles report, warnings for duplicate titles and members while typing, notice ten days before the next inspection.
* **Changed rules**: Faculty and staff borrow for 30 days, the due date can be chosen, visiting faculty is registered by CNIC, new material needs its ISBN or ISSN, purchased material needs its store, new accession numbers are plain numbers, a ready reservation waits 7 days in new installations.
* **New look**: Light and dark theme for the whole application, new logo and program icon, new loading, sign in and sign up screens, new sidebar colours.
* **Security**: The first password of a built in account works only once, and unused built in accounts are closed.
* **Platform**: .NET 11 with the current version of every library. .NET 8 gets no more security updates.
* **Corrected**: The loading screen keeps moving on a slow disk. The record of a backup is complete after it was restored. The page scrolls when the mouse is over a short list. Backups, reports and certificates failed when Windows Security protected the Documents folder. The mouse wheel no longer changes a drop down list while a form is scrolled. Searches ignore upper and lower case. New arrivals are really counted. Restore is really applied at startup, reservations and fines are processed in the background, emails are shown as sent only when the mail server accepted them, members who returned their material get no reminders.
* **Changed**: New design, SMTP password encrypted, Urdu in PDF reports, automatic upgrade of older databases, much faster lists in large libraries.
* **Before release**: See `KNOWN ISSUES.md`.

---

## Version 1.0.0 (Internal Demo Build)
**Release Date**: June 10, 2026  
**Build Target**: net8.0-windows  
**Status**: Internal University Demo Ready

---

## 1. Feature Summary
This release marks the baseline completion of the **Ilm o Kutub System** desktop university library system.
* **Splash Screen Startup Polish**: Centered launch screen showing loading messages and assembly version.
* **Catalog & Circulation**: Author, publisher, subcategory hierarchy validations, and checkout/return modes (Pay Now, Pay Later, Waive).
* **Database & File Security**: Singleton Mutex instance lock, database-level operations lease locks, and verified staged database restore staging.
* **Clearanace Certifications**: Automated library clearance reviews blocking on active borrows or fines, producing signed PDF clearance certificates.
* **Reports and Analytics**: 16 distinct administrative reports exporting to CSV, ClosedXML Excel, and custom PDF.
* **Secure Document Upload**: Administrative document vault with allowed extension and file-signature verification.

---

## 2. Build & Test Status
* **Compilation**: Succeeded with **0 warnings** and **0 errors** on clean build.
* **Automated Tests**: **302 integration tests** executed and passed successfully.
* **Smoke Testing**: Validated executable, appsettings.json, required core assemblies, and database isolation.
* **Security Scanning**: Passed all 11 security scans.
* **Release Tag**: Annotated tag `v1.0.0-demo` pushed for baseline (Phase 12G).

---

## 3. Splash Screen Integration
During startup, the application displays a borderless `SplashWindow` to manage user expectations during heavy operations. It handles initialization, locks checking, database staging, and migrations cleanly, shutting down and reporting error dialogs if fatal faults occur.

---

## 4. Upgrade & Update Notes
* **ClickOnce Rollout**: Clients pull updates automatically before startup from the university intranet server.
* **Data Relocation**: Database stays in `%LOCALAPPDATA%\Ilm-o-Kutub System` to prevent updates from overwriting active files.

---

## 5. Backup Before Update Instruction
> [!IMPORTANT]
> Always perform a manual verified database backup via the **Backup Management** UI before modifying the publish folder or installing a new client version. Check that the `PRAGMA integrity_check` passes and preserve the SHA-256 hash.

---

## 6. Known Limitations
* **Local Database**: Supabase cloud sync is planned but deferred; the system operates purely offline on SQLite.
* **Certificates**: Manifests use a development test certificate. Active university-wide rollouts must be signed by the university Enterprise CA.
* **SMTP Secrets**: Settings are saved in SQLite settings; dynamic encryption of configuration settings is deferred.
