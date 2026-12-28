using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace KicsitLibrary.Data
{
    /// <summary>
    /// Compares an existing SQLite database with the EF model and adds whatever is missing.
    /// It only ever adds tables, columns and indexes. It never drops, renames or rewrites data, and it can run
    /// on every start because an up to date database produces no work.
    /// </summary>
    public static class SqliteSchemaSynchronizer
    {
        public const string BackupFolderName = "SchemaBackups";

        /// <summary>
        /// Copies the database next to the original when an upgrade is about to change an existing installation.
        /// Returns the backup path, or null when no backup was needed.
        /// </summary>
        public static async Task<string?> BackupBeforeUpgradeAsync(
            KicsitLibraryDbContext context,
            DbConnection connection)
        {
            var databasePath = new SqliteConnectionStringBuilder(connection.ConnectionString).DataSource;
            if (string.IsNullOrWhiteSpace(databasePath) ||
                databasePath.Equals(":memory:", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(databasePath))
            {
                return null;
            }

            var existingTables = await ReadNamesAsync(connection, "table");
            if (!existingTables.Contains("Users") || !await HasStructuralGapsAsync(context, connection, existingTables))
            {
                return null;
            }

            var folder = Path.Combine(
                Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? string.Empty,
                BackupFolderName);
            Directory.CreateDirectory(folder);
            var backupPath = Path.Combine(
                folder,
                $"{Path.GetFileNameWithoutExtension(databasePath)}-before-upgrade-" +
                $"{DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture)}.bak");

            await using var command = connection.CreateCommand();
            command.CommandText = "VACUUM INTO $path;";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$path";
            parameter.Value = backupPath;
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync();
            return backupPath;
        }

        public static async Task SynchronizeAsync(
            KicsitLibraryDbContext context,
            DbConnection connection)
        {
            var designModel = context.GetService<IDesignTimeModel>().Model;
            var operations = context.GetService<IMigrationsModelDiffer>()
                .GetDifferences(null, designModel.GetRelationalModel());
            var generator = context.GetService<IMigrationsSqlGenerator>();

            // 1. Tables that do not exist yet
            var existingTables = await ReadNamesAsync(connection, "table");
            var missingTables = operations
                .OfType<CreateTableOperation>()
                .Where(operation => !existingTables.Contains(operation.Name))
                .ToList<MigrationOperation>();
            await ExecuteAsync(connection, generator, designModel, missingTables);

            // 2. Columns that do not exist yet
            foreach (var table in context.Model.GetRelationalModel().Tables)
            {
                if (!existingTables.Contains(table.Name))
                {
                    continue;
                }

                var existingColumns = await ReadColumnsAsync(connection, table.Name);
                foreach (var column in table.Columns.Where(column => !existingColumns.Contains(column.Name)))
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText =
                        $"ALTER TABLE \"{table.Name}\" ADD COLUMN \"{column.Name}\" {DescribeColumn(column)};";
                    await command.ExecuteNonQueryAsync();
                }
            }

            // 3. Indexes that do not exist yet
            var existingIndexes = await ReadNamesAsync(connection, "index");
            foreach (var index in operations
                         .OfType<CreateIndexOperation>()
                         .Where(operation => !existingIndexes.Contains(operation.Name)))
            {
                try
                {
                    await ExecuteAsync(connection, generator, designModel, [index]);
                }
                catch (SqliteException) when (index.IsUnique)
                {
                    // Old data can contain duplicates. The service layer still blocks new ones,
                    // so the records are kept and only the constraint is skipped.
                }
            }
        }

        private static async Task<bool> HasStructuralGapsAsync(
            KicsitLibraryDbContext context,
            DbConnection connection,
            IReadOnlySet<string> existingTables)
        {
            foreach (var table in context.Model.GetRelationalModel().Tables)
            {
                if (!existingTables.Contains(table.Name))
                {
                    return true;
                }

                var columns = await ReadColumnsAsync(connection, table.Name);
                if (table.Columns.Any(column => !columns.Contains(column.Name)))
                {
                    return true;
                }
            }

            return false;
        }

        private static async Task ExecuteAsync(
            DbConnection connection,
            IMigrationsSqlGenerator generator,
            IModel model,
            IReadOnlyList<MigrationOperation> operations)
        {
            if (operations.Count == 0)
            {
                return;
            }

            foreach (var migrationCommand in generator.Generate(operations, model))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = migrationCommand.CommandText;
                await command.ExecuteNonQueryAsync();
            }
        }

        private static string DescribeColumn(IColumn column)
        {
            if (column.IsNullable)
            {
                return $"{column.StoreType} NULL";
            }

            var property = column.PropertyMappings.First().Property;
            object? value = null;
            var clrType = property.DeclaringType.ClrType;
            if (!clrType.IsAbstract && clrType.GetConstructor(Type.EmptyTypes) != null && property.PropertyInfo != null)
            {
                value = property.PropertyInfo.GetValue(Activator.CreateInstance(clrType));
            }

            value ??= property.ClrType == typeof(string)
                ? string.Empty
                : Activator.CreateInstance(property.ClrType);
            var mapping = property.GetRelationalTypeMapping();
            return $"{column.StoreType} NOT NULL DEFAULT {mapping.GenerateSqlLiteral(value)}";
        }

        private static async Task<HashSet<string>> ReadNamesAsync(DbConnection connection, string type)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT name FROM sqlite_master WHERE type = '{type}';";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                names.Add(reader.GetString(0));
            }

            return names;
        }

        private static async Task<HashSet<string>> ReadColumnsAsync(DbConnection connection, string table)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info(\"{table}\");";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                names.Add(reader.GetString(1));
            }

            return names;
        }
    }
}
