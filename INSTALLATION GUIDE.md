# Installation Guide - Ilm o Kutub System

How to put the application on the library computer. It is made for **one computer at a time**: several computers cannot work with the same database.

---

## 1. Requirements
* Windows 10 or Windows 11, 64 bit.
* About 250 MB of free space for the program, plus space for backups.
* Nothing else when the package was made with `-SelfContained`. Otherwise the .NET 11 Desktop Runtime (x64) must be installed.

---

## 2. Create the Package
Run this in the repository folder on the development computer. It needs the .NET 11 SDK, which `dotnet --list-sdks` shows. It builds the solution, runs all tests and stops if one of them fails.
```powershell
powershell -ExecutionPolicy Bypass ./scripts/deployment_smoke_test.ps1 -SelfContained -Zip
```
The result is `artifacts/deployment-smoke/publish.zip`.

---

## 3. Install
1. Extract the ZIP file into a normal folder such as `D:\Library`.
2. Start `KicsitLibrary.Desktop.exe`. The program is not signed, so Windows may show a warning the first time. Choose **More info** and **Run anyway**.
3. The first start creates an empty database with the built in accounts. Their first passwords are defined in `DbSeeder.cs` and are given out privately.
4. Sign in as `superadmin`. The application asks for a new password at once and then closes the other built in accounts. Open the ones you need in **User Management** with **Reactivate**, which shows a temporary password for each.
5. Check **Settings**: institution and library name, loan period, limits, renewals and fine per day.
6. Use **Import from Excel** to add books and members. Save the template there, try ten rows first, and then import the full file.
7. Turn on automatic backups in **Backup**, and copy the backups to another drive regularly.

Email is optional. Enter the SMTP details in **Settings** and use **Send Test Email**. Gmail needs an app password.

---

## 4. Where the Data Is

| Data | Place |
|---|---|
| Database | `KicsitLibrary.db` beside the program |
| Database, if the program folder cannot be written (for example `C:\Program Files`) | `%LOCALAPPDATA%\Ilm-o-Kutub System\` |
| Backups, reports, certificates | `Ilm-o-Kutub Backups`, `Ilm-o-Kutub Reports` and `Ilm-o-Kutub Certificates` in Documents |
| Uploaded documents | `Documents\Ilm-o-Kutub System\Documents` |
| Log files | `%LOCALAPPDATA%\Ilm-o-Kutub System\Logs` |

`%LOCALAPPDATA%` belongs to one Windows account. With the program in `C:\Program Files`, every Windows account would get its own database. Prefer a folder such as `D:\Library`, or always use the same Windows account.

> [!CAUTION]
> Never delete `KicsitLibrary.db` or a `-wal`, `-shm` or `-journal` file beside it.

---

## 5. Update to a New Version
1. Create a backup in the application and close it.
2. Copy the files of the new package over the old ones. The package holds no database, so the data stays.
3. Start the application. An older database is upgraded automatically after a copy was saved in the `SchemaBackups` folder beside it.

---

## 6. Move to Another Computer
Create a backup on the old computer, install the program on the new one, and use **Restore**. Close the application and start it again to finish.

Passwords for SMTP and other services are encrypted for the old computer. Enter them again in **Settings**.
