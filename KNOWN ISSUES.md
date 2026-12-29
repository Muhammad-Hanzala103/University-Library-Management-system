# Known Issues and Limitations

The state of the current version. Finished work is described in `README.md`.

---

## 1. Not Verified Yet
- The main workflows were operated on one Windows 11 computer. Other Windows versions, a real printer and the password reset link from a real email still need a check.
- Printed barcode labels were read by software from a 300 dpi image. Print one sheet at 100 percent and scan it before using sticker paper.
- Email was tested with a local test server. Microsoft and Google sign in, SMS and WhatsApp were never tested with the real services.

## 2. Limits by Design
- **One computer:** SQLite is a local file and a lock allows one running copy. The code can select SQL Server or PostgreSQL, but this was never tested, and the automatic database upgrade and the backups work with SQLite only.
- **No cloud sync:** all data stays on the computer. Copy backups to another place yourself.
- **Background work:** reminders, email delivery and automatic backups run only while the application is open.
- **No installer:** the program is copied as a folder. It is not signed, so Windows can show a warning.
- **Schema changes** are made at startup by `SqliteSchemaSynchronizer`, not by EF Core migrations. It adds tables, columns and indexes and never removes any. Foreign keys are not added to existing tables.

## 3. Missing Features
- Fines count every day, including holidays.
- Library cards are shown on screen but have no print layout.
- There is no online catalog for students and no dark theme.
- Attachments of older audit and visit records can only be viewed. New files belong in **Documents**.

## 4. Things to Know
- **Accounts:** the first password of a built in account must be changed at the first sign in. When the super administrator has done this, built in accounts that nobody used are closed. **Reactivate** in User Management opens one with a new temporary password.
- **Files:** backups, reports, certificates and documents go to the Documents folder. When Windows Security forbids this (Controlled folder access), they go to `Library Files` beside the program.
- **Secrets:** SMTP and service passwords are encrypted for one computer with DPAPI. After a move they must be entered again. The database itself is not encrypted, so protect the computer and the backups.
- **Urdu in PDF:** Urdu is drawn with a font of the computer. It prints correctly but cannot be searched or copied. CSV and Excel keep it as text.
- **ISBN lookup:** Google Books has a daily limit for everyone without a key, and Open Library contains wrong entries. Check the details before saving.
- **New accession numbers** are plain numbers that continue after the highest one, for example 4051 after 4050. Existing numbers are not changed.
- **Semester promotion** is started by a person on the Students page. It does not run by itself, and it cannot be undone in one step, so create a backup first.
- **New arrivals** are counted from the purchase date. Imported books without a purchase date get the day of the import.
- **Import:** existing records are never changed. Rows without an accession number are skipped when their title is already in the catalog.
- **Documents:** archiving a document keeps its file on disk. Uploads are checked by file type and signature, not by a virus scanner.
- **Restore:** needs the `.db` file, not the ZIP file, and is finished at the next start.
- **Overdue Reminders:** showing returned items can take several seconds in a library with a long history.

## 5. Tests
- Eight tests depend on file locks and path rules of Windows and fail on Linux. One test needs PowerShell.
- ViewModels and windows have no automated tests, because the test project does not target Windows.
