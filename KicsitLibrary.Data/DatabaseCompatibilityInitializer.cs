using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Data
{
    public static class DatabaseCompatibilityInitializer
    {
        private static readonly IReadOnlyDictionary<string, string> NotificationColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["IssueRecordId"] = "INTEGER NULL",
                ["RecipientName"] = "TEXT NOT NULL DEFAULT ''",
                ["RecipientCode"] = "TEXT NOT NULL DEFAULT ''",
                ["RecipientEmail"] = "TEXT NULL",
                ["RetryCount"] = "INTEGER NOT NULL DEFAULT 0",
                ["LastAttemptAt"] = "TEXT NULL",
                ["ReadAt"] = "TEXT NULL",
                ["DeduplicationKey"] = "TEXT NULL"
            };

        private static readonly IReadOnlyDictionary<string, string> StudentClearanceColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ClearedByUserId"] = "INTEGER NULL"
            };

        private static readonly IReadOnlyDictionary<string, string> FacultyClearanceColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ClearanceStatus"] = "TEXT NOT NULL DEFAULT 'NotCleared'",
                ["ClearanceDate"] = "TEXT NULL",
                ["ClearanceRemarks"] = "TEXT NULL",
                ["ClearedByUserId"] = "INTEGER NULL"
            };

        private static readonly IReadOnlyDictionary<string, string> DocumentUploadColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["UploadedBy"] = "TEXT NOT NULL DEFAULT ''",
                ["OriginalFileName"] = "TEXT NOT NULL DEFAULT ''",
                ["StoredFileName"] = "TEXT NOT NULL DEFAULT ''",
                ["StoredFilePath"] = "TEXT NOT NULL DEFAULT ''",
                ["FileExtension"] = "TEXT NOT NULL DEFAULT ''",
                ["ContentType"] = "TEXT NOT NULL DEFAULT ''",
                ["FileSizeBytes"] = "INTEGER NOT NULL DEFAULT 0",
                ["FileSha256"] = "TEXT NOT NULL DEFAULT ''",
                ["RelatedEntityType"] = "TEXT NOT NULL DEFAULT ''",
                ["RelatedEntityId"] = "INTEGER NULL",
                ["DeletedBy"] = "TEXT NOT NULL DEFAULT ''"
            };

        private static readonly IReadOnlyDictionary<string, string> CategoryColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ParentCategoryId"] = "INTEGER NULL"
            };

        private static readonly IReadOnlyDictionary<string, string> BookCopyColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Source"] = "TEXT NULL",
                ["Remarks"] = "TEXT NULL"
            };

        private static readonly IReadOnlyDictionary<string, string> BookMasterColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MaterialType"] = "TEXT NOT NULL DEFAULT 'Book'"
            };

        private static readonly IReadOnlyDictionary<string, string> VisitRecordColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Contact"] = "TEXT NULL",
                ["Remarks"] = "TEXT NULL"
            };

        private static readonly IReadOnlyDictionary<string, string> UserColumns =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["IsTwoFactorEnabled"] = "INTEGER NOT NULL DEFAULT 0",
                ["TwoFactorMethod"] = "TEXT NULL",
                ["TwoFactorEmail"] = "TEXT NULL",
                ["PendingOtpHash"] = "TEXT NULL",
                ["PendingOtpExpiresAt"] = "TEXT NULL",
                ["PendingOtpAttempts"] = "INTEGER NOT NULL DEFAULT 0",
                ["PendingOtpCreatedAt"] = "TEXT NULL",
                ["PasswordResetTokenHash"] = "TEXT NULL",
                ["PasswordResetTokenExpiresAt"] = "TEXT NULL",
                ["PasswordResetTokenUsed"] = "INTEGER NOT NULL DEFAULT 0",
                ["PasswordResetRequestedAt"] = "TEXT NULL",
                ["LastLoginAt"] = "TEXT NULL",
                ["ExternalProvider"] = "TEXT NULL",
                ["ExternalProviderUserId"] = "TEXT NULL",
                ["PhoneNumber"] = "TEXT NULL",
                ["IsPhoneVerified"] = "INTEGER NOT NULL DEFAULT 0",
                ["AccountStatus"] = "TEXT NULL",
                ["Role"] = "TEXT NULL",
                ["CreatedByAdmin"] = "INTEGER NOT NULL DEFAULT 0",
                ["RequiresPasswordChange"] = "INTEGER NOT NULL DEFAULT 0",
                ["LinkedStudentId"] = "INTEGER NULL",
                ["LinkedFacultyStaffId"] = "INTEGER NULL"
            };

        public static async Task ApplyAsync(KicsitLibraryDbContext context)
        {
            if (!string.Equals(
                    context.Database.ProviderName,
                    "Microsoft.EntityFrameworkCore.Sqlite",
                    StringComparison.Ordinal))
            {
                return;
            }

            var connection = context.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose)
            {
                await connection.OpenAsync();
            }

            try
            {
                // An existing database is copied before its structure is touched.
                await SqliteSchemaSynchronizer.BackupBeforeUpgradeAsync(context, connection);

                await AddMissingColumnsAsync(connection, "BookMasters", BookMasterColumns);
                await AddMissingColumnsAsync(connection, "Categories", CategoryColumns);
                await AddMissingColumnsAsync(connection, "BookCopies", BookCopyColumns);
                await AddMissingColumnsAsync(connection, "NotificationRecords", NotificationColumns);
                await AddMissingColumnsAsync(connection, "Students", StudentClearanceColumns);
                await AddMissingColumnsAsync(connection, "FacultyStaff", FacultyClearanceColumns);
                await AddMissingColumnsAsync(connection, "VisitRecords", VisitRecordColumns);
                await AddMissingColumnsAsync(connection, "Users", UserColumns);
                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "DocumentUploads" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_DocumentUploads" PRIMARY KEY AUTOINCREMENT,
                        "DocumentTitle" TEXT NOT NULL,
                        "DocumentType" TEXT NOT NULL,
                        "VersionNumber" TEXT NOT NULL,
                        "UploadDate" TEXT NOT NULL,
                        "UploadedByUserId" INTEGER NOT NULL,
                        "UploadedBy" TEXT NOT NULL DEFAULT '',
                        "OriginalFileName" TEXT NOT NULL DEFAULT '',
                        "StoredFileName" TEXT NOT NULL DEFAULT '',
                        "StoredFilePath" TEXT NOT NULL DEFAULT '',
                        "FilePath" TEXT NOT NULL,
                        "FileExtension" TEXT NOT NULL DEFAULT '',
                        "ContentType" TEXT NOT NULL DEFAULT '',
                        "FileSizeBytes" INTEGER NOT NULL DEFAULT 0,
                        "FileSha256" TEXT NOT NULL DEFAULT '',
                        "Description" TEXT NULL,
                        "ActiveStatus" INTEGER NOT NULL,
                        "ExpiryDate" TEXT NULL,
                        "Remarks" TEXT NULL,
                        "RelatedEntityType" TEXT NOT NULL DEFAULT '',
                        "RelatedEntityId" INTEGER NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL,
                        "DeletedBy" TEXT NOT NULL DEFAULT ''
                    );
                    """);
                await AddMissingColumnsAsync(connection, "DocumentUploads", DocumentUploadColumns);
                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "StockVerificationSessions" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_StockVerificationSessions" PRIMARY KEY AUTOINCREMENT,
                        "SessionNumber" TEXT NOT NULL,
                        "StartedAt" TEXT NOT NULL,
                        "CompletedAt" TEXT NULL,
                        "Status" TEXT NOT NULL,
                        "StartedByUserId" INTEGER NOT NULL,
                        "CompletedByUserId" INTEGER NULL,
                        "Remarks" TEXT NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL
                    );
                    """);
                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "StockVerificationEntries" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_StockVerificationEntries" PRIMARY KEY AUTOINCREMENT,
                        "SessionId" INTEGER NOT NULL,
                        "BookCopyId" INTEGER NOT NULL,
                        "ExpectedStatus" TEXT NOT NULL,
                        "ActualStatus" TEXT NULL,
                        "VerificationRemarks" TEXT NULL,
                        "VerifiedAt" TEXT NULL,
                        "VerifiedByUserId" INTEGER NULL,
                        "IsMismatch" INTEGER NOT NULL DEFAULT 0,
                        "IsReconciled" INTEGER NOT NULL DEFAULT 0,
                        "ReconciledAt" TEXT NULL,
                        "ReconciledByUserId" INTEGER NULL,
                        "ReconciliationReason" TEXT NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL
                    );
                    """);
                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "BackupHistories" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_BackupHistories" PRIMARY KEY AUTOINCREMENT,
                        "BackupFileName" TEXT NOT NULL,
                        "BackupFilePath" TEXT NOT NULL,
                        "CompressedFilePath" TEXT NULL,
                        "BackupSizeBytes" INTEGER NOT NULL DEFAULT 0,
                        "ChecksumSha256" TEXT NULL,
                        "CreatedByUserId" INTEGER NOT NULL,
                        "CreatedByUserName" TEXT NOT NULL,
                        "VerifiedAt" TEXT NULL,
                        "VerificationStatus" TEXT NOT NULL DEFAULT 'Pending',
                        "Reason" TEXT NULL,
                        "Status" TEXT NOT NULL DEFAULT 'InProgress',
                        "ErrorMessage" TEXT NULL,
                        "MetadataJson" TEXT NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL
                    );
                    """);
                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "RestoreHistories" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_RestoreHistories" PRIMARY KEY AUTOINCREMENT,
                        "BackupFilePath" TEXT NOT NULL,
                        "SafetyBackupFilePath" TEXT NULL,
                        "RestoredDatabasePath" TEXT NOT NULL,
                        "RequestedByUserId" INTEGER NOT NULL,
                        "RequestedByUserName" TEXT NOT NULL,
                        "StartedAt" TEXT NOT NULL,
                        "FinishedAt" TEXT NULL,
                        "Status" TEXT NOT NULL DEFAULT 'Started',
                        "Reason" TEXT NULL,
                        "ErrorMessage" TEXT NULL,
                        "RolledBack" INTEGER NOT NULL DEFAULT 0,
                        "ChecksumSha256" TEXT NULL,
                        "MetadataJson" TEXT NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL
                    );
                    """);
                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "DatabaseRelocationHistories" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_DatabaseRelocationHistories" PRIMARY KEY AUTOINCREMENT,
                        "SourceDatabasePath" TEXT NOT NULL,
                        "TargetDatabasePath" TEXT NOT NULL,
                        "SafetyBackupPath" TEXT NULL,
                        "RequestedByUserId" INTEGER NOT NULL,
                        "RequestedByUserName" TEXT NOT NULL,
                        "StartedAt" TEXT NOT NULL,
                        "FinishedAt" TEXT NULL,
                        "Status" TEXT NOT NULL DEFAULT 'Started',
                        "Reason" TEXT NULL,
                        "ErrorMessage" TEXT NULL,
                        "RollbackPerformed" INTEGER NOT NULL DEFAULT 0,
                        "MetadataJson" TEXT NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL
                    );
                    """);

                await context.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "VisitorFeedbacks" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_VisitorFeedbacks" PRIMARY KEY AUTOINCREMENT,
                        "VisitorName" TEXT NOT NULL,
                        "CNIC" TEXT NULL,
                        "Phone" TEXT NULL,
                        "Email" TEXT NULL,
                        "VisitPurpose" TEXT NOT NULL,
                        "FeedbackType" TEXT NOT NULL,
                        "FeedbackText" TEXT NOT NULL,
                        "Status" TEXT NOT NULL,
                        "ReviewedRemarks" TEXT NULL,
                        "ReviewedByUserId" INTEGER NULL,
                        "CreatedAt" TEXT NOT NULL,
                        "UpdatedAt" TEXT NULL,
                        "IsDeleted" INTEGER NOT NULL DEFAULT 0,
                        "DeletedAt" TEXT NULL,
                        "DeletedReason" TEXT NULL,
                        "DeletedByUserId" INTEGER NULL
                    );
                    """);

                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_NotificationRecords_IssueRecordId\" " +
                    "ON \"NotificationRecords\" (\"IssueRecordId\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_NotificationRecords_CreatedAt\" " +
                    "ON \"NotificationRecords\" (\"CreatedAt\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_NotificationRecords_DeduplicationKey\" " +
                    "ON \"NotificationRecords\" (\"DeduplicationKey\") " +
                    "WHERE \"DeduplicationKey\" IS NOT NULL;");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_Students_ClearanceStatus\" " +
                    "ON \"Students\" (\"ClearanceStatus\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_FacultyStaff_ClearanceStatus\" " +
                    "ON \"FacultyStaff\" (\"ClearanceStatus\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_StockVerificationSessions_SessionNumber\" ON \"StockVerificationSessions\" (\"SessionNumber\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_StockVerificationEntries_SessionId_BookCopyId\" ON \"StockVerificationEntries\" (\"SessionId\", \"BookCopyId\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_BackupHistories_CreatedAt\" ON \"BackupHistories\" (\"CreatedAt\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_BackupHistories_Status\" ON \"BackupHistories\" (\"Status\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_BackupHistories_CreatedByUserName\" ON \"BackupHistories\" (\"CreatedByUserName\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_RestoreHistories_StartedAt\" ON \"RestoreHistories\" (\"StartedAt\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_RestoreHistories_Status\" ON \"RestoreHistories\" (\"Status\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_RestoreHistories_RequestedByUserName\" ON \"RestoreHistories\" (\"RequestedByUserName\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DatabaseRelocationHistories_StartedAt\" ON \"DatabaseRelocationHistories\" (\"StartedAt\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DatabaseRelocationHistories_Status\" ON \"DatabaseRelocationHistories\" (\"Status\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DatabaseRelocationHistories_RequestedByUserName\" ON \"DatabaseRelocationHistories\" (\"RequestedByUserName\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DocumentUploads_DocumentType\" ON \"DocumentUploads\" (\"DocumentType\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DocumentUploads_UploadDate\" ON \"DocumentUploads\" (\"UploadDate\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DocumentUploads_UploadedBy\" ON \"DocumentUploads\" (\"UploadedBy\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DocumentUploads_RelatedEntityType_RelatedEntityId\" ON \"DocumentUploads\" (\"RelatedEntityType\", \"RelatedEntityId\");");
                await context.Database.ExecuteSqlRawAsync(
                    "CREATE INDEX IF NOT EXISTS \"IX_DocumentUploads_FileSha256\" ON \"DocumentUploads\" (\"FileSha256\");");

                // The EF model is the source of truth for everything the historical steps above do not cover.
                await SqliteSchemaSynchronizer.SynchronizeAsync(context, connection);
                await ApplyDataCorrectionsAsync(connection);
            }
            finally
            {
                if (shouldClose)
                {
                    await connection.CloseAsync();
                }
            }
        }

        /// <summary>
        /// Small, repeatable corrections for values written by earlier builds. No record is removed.
        /// </summary>
        private static async Task ApplyDataCorrectionsAsync(System.Data.Common.DbConnection connection)
        {
            string[] statements =
            [
                // Material types were stored as numbers by earlier builds.
                """
                UPDATE "BookMasters" SET "MaterialType" = CASE CAST("MaterialType" AS TEXT)
                    WHEN '0' THEN 'Book' WHEN '1' THEN 'Journal' WHEN '2' THEN 'Magazine' WHEN '3' THEN 'Newspaper' END
                WHERE CAST("MaterialType" AS TEXT) IN ('0', '1', '2', '3');
                """,
                // Earlier account requests kept the member number in a legacy column.
                """
                UPDATE "Users" SET "MemberNumber" = CAST("LinkedFacultyStaffId" AS TEXT)
                WHERE "MemberNumber" IS NULL AND "LinkedFacultyStaffId" IS NOT NULL
                  AND CAST("LinkedFacultyStaffId" AS TEXT) <> '';
                """,
                // Earlier builds marked a fine as partly paid even when nothing had been paid.
                """
                UPDATE "Fines" SET "PaymentStatus" = 'Unpaid'
                WHERE "PaymentStatus" = 'Partial' AND CAST("PaidAmount" AS REAL) = 0 AND CAST("WaivedAmount" AS REAL) = 0;
                """,
                // Earlier builds stored one time codes inside notification text. They must not remain readable.
                """
                UPDATE "NotificationRecords" SET "Message" = 'The one time code was removed for security.'
                WHERE ("Subject" = 'Password Reset Request' AND "Message" LIKE 'Your password reset code is:%')
                   OR ("NotificationType" = 'TwoFactorOtp' AND "Message" LIKE '%verification code is:%');
                """
            ];

            foreach (var statement in statements)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = statement;
                await command.ExecuteNonQueryAsync();
            }
        }

        private static async Task AddMissingColumnsAsync(
            System.Data.Common.DbConnection connection,
            string tableName,
            IReadOnlyDictionary<string, string> columns)
        {
            var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = $"PRAGMA table_info('{tableName}');";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    existingColumns.Add(reader.GetString(1));
                }
            }

            foreach (var column in columns)
            {
                if (existingColumns.Contains(column.Key))
                {
                    continue;
                }

                await using var alterCommand = connection.CreateCommand();
                alterCommand.CommandText =
                    $"ALTER TABLE \"{tableName}\" ADD COLUMN \"{column.Key}\" {column.Value};";
                await alterCommand.ExecuteNonQueryAsync();
            }
        }
    }
}
