// --------------------------------------------------------------------------
// Gurux Ltd
//
// Copyright (c) Gurux Ltd.
//
// This file is part of Gurux Device Framework.
//
// Commit: $Format:%H$
// Date:   $Format:%cI$
//
// This software is available under either of the following licenses:
//
// 1. GNU General Public License, version 2 only (GPL-2.0-only).
//    See the LICENSE file included with this distribution.
//
// 2. A commercial license granted by Gurux Ltd under a separate written
//    agreement. Use under this option requires a valid commercial license
//    and is governed by the terms of that agreement.
//
// If you have not obtained a commercial license from Gurux Ltd,
// use of this software is governed by GPL-2.0-only.
//
// Commercial licensing: https://www.gurux.fi/
//
// SPDX-License-Identifier: GPL-2.0-only OR LicenseRef-Gurux-Commercial
// --------------------------------------------------------------------------

using Gurux.Service.Orm;
using Gurux.Service.Orm.Common.Enums;
using System.Data;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Retires known single-column AMI indexes only when a usable unique key covers them.</summary>
internal static class GXRedundantIndexMigration
{
    /// <summary>Historical table and key names in the order required for prefix lookups.</summary>
    private static readonly Dictionary<string, string[]> _keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GXModuleProperty"] = ["Module", "Name"],
        ["GXAgentVersion"] = ["Agent", "Number"],
        ["GXWorkflowProperty"] = ["Workflow", "Name"],
        ["GXScriptTemplateRelease"] = ["CatalogId", "Version"],
        ["GXModuleOperation"] = ["ModuleId", "Kind", "OperationId"],
        ["GXModuleVersion"] = ["Module", "Number"],
        ["GXScriptDependency"] = ["ScriptId", "Name"],
        ["GXNotificationProperty"] = ["Notification", "Module", "Name"],
        ["GXDeviceGroupProperty"] = ["DeviceGroup", "Module", "Name"],
        ["GXDeviceProperty"] = ["Device", "Module", "Name"],
        ["GXChangeHistoryItem"] = ["EntityType", "EntityId", "Revision"],
        ["GXObject"] = ["Device", "Template"],
        ["GXLocalizedResource"] = ["Language", "Hash"],
        ["GXObjectProperty"] = ["Object", "Module", "Name"],
        ["GXAttributeProperty"] = ["Attribute", "Module", "Name"],
        ["GXTriggerProperty"] = ["Trigger", "Name"],
        ["GXScriptProperty"] = ["Script", "Name"],
    };

    /// <summary>Reads physical key columns without modifying the schema or using cached descriptions.</summary>
    /// <param name="db">Open AMI database.</param>
    /// <param name="transaction">Optional transaction shared with the schema preview.</param>
    /// <returns>Known ordinary indexes covered by the expected complete unique key.</returns>
    internal static List<(string Table, string Index)> Pending(GXDbConnection db, IDbTransaction? transaction = null)
    {
        using IDbCommand command = db.Connection.CreateCommand();
        command.Transaction = transaction;
        string tables = string.Join(",", _keys.Keys.Select(name => $"'{name.ToUpperInvariant()}'"));
        // Keep unsupported columns as nulls so a partial match cannot qualify a wider index.
        command.CommandText = db.DatabaseType switch
        {
            DatabaseType.SqLite => $"""
                SELECT t.name, i.name, i."unique", k.seqno,
                       CASE WHEN k.desc = 0 AND k.coll = 'BINARY' THEN k.name END
                FROM main.sqlite_schema t JOIN pragma_index_list(t.name, 'main') i
                JOIN pragma_index_xinfo(i.name, 'main') k
                WHERE t.type = 'table' AND upper(t.name) IN ({tables})
                  AND i.partial = 0 AND i.origin = 'c' AND k.key = 1
                """,
            DatabaseType.MySQL or DatabaseType.MariaDB => $"""
                SELECT table_name, index_name, 1 - non_unique, seq_in_index,
                       CASE WHEN sub_part IS NULL AND collation = 'A' THEN column_name END
                FROM information_schema.statistics
                WHERE table_schema = DATABASE() AND upper(table_name) IN ({tables})
                  AND index_type = 'BTREE' AND {VisibilityFilter(command)}
                """,
            DatabaseType.MSSQL => $"""
                SELECT t.name, i.name, i.is_unique, k.index_column_id,
                       CASE WHEN k.is_descending_key = 0 AND k.is_included_column = 0 THEN c.name END
                FROM sys.tables t JOIN sys.indexes i ON i.object_id = t.object_id
                JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = i.index_id
                JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id
                WHERE t.schema_id = SCHEMA_ID() AND upper(t.name) IN ({tables})
                  AND i.type IN (1,2) AND (i.type = 2 OR i.is_unique = 1)
                  AND i.is_disabled = 0 AND i.is_hypothetical = 0 AND i.has_filter = 0
                """,
            DatabaseType.PostgreSQL => $"""
                SELECT t.relname, i.relname, x.indisunique, k.n,
                       CASE WHEN x.indoption[k.n] = 0 AND x.indcollation[k.n] = a.attcollation
                            AND op.opcdefault THEN a.attname END
                FROM pg_index x JOIN pg_class t ON t.oid = x.indrelid
                JOIN pg_namespace s ON s.oid = t.relnamespace
                JOIN pg_class i ON i.oid = x.indexrelid JOIN pg_am m ON m.oid = i.relam
                CROSS JOIN LATERAL generate_series(0, x.indnatts - 1) k(n)
                LEFT JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = x.indkey[k.n]
                LEFT JOIN pg_opclass op ON op.oid = x.indclass[k.n]
                WHERE s.nspname = current_schema() AND upper(t.relname) IN ({tables})
                  AND m.amname = 'btree' AND x.indisvalid AND x.indisready AND x.indpred IS NULL
                  AND x.indexprs IS NULL AND NOT x.indisexclusion AND NOT x.indisclustered
                  AND NOT i.relispartition
                """,
            DatabaseType.Oracle => $"""
                SELECT i.table_name, i.index_name, CASE WHEN i.uniqueness = 'UNIQUE' THEN 1 ELSE 0 END,
                       k.column_position, CASE WHEN k.descend = 'ASC' THEN k.column_name END
                FROM user_indexes i JOIN user_ind_columns k ON k.index_name = i.index_name
                WHERE upper(i.table_name) IN ({tables}) AND i.table_owner = USER AND USER = SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA')
                  AND i.index_type = 'NORMAL' AND i.status = 'VALID' AND i.visibility = 'VISIBLE'
                  AND NOT EXISTS (SELECT 1 FROM user_constraints c WHERE c.index_name = i.index_name
                                  AND i.uniqueness = 'NONUNIQUE')
                """,
            _ => string.Empty
        };
        if (command.CommandText.Length == 0)
        {
            return [];
        }
        var rows = new List<(string Table, string Index, bool Unique, int Position, string? Column)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), Convert.ToBoolean(reader.GetValue(2)),
                Convert.ToInt32(reader.GetValue(3)), reader.IsDBNull(4) ? null : reader.GetString(4)));
        }
        var pending = new List<(string Table, string Index)>();
        foreach (var table in rows.GroupBy(row => row.Table))
        {
            if (!_keys.TryGetValue(table.Key, out var columns))
            {
                continue;
            }
            var indexes = table.GroupBy(row => (row.Index, row.Unique));
            if (!indexes.Any(index => index.Key.Unique && index.OrderBy(row => row.Position)
                .Select(row => row.Column).SequenceEqual(columns, StringComparer.OrdinalIgnoreCase)))
            {
                continue;
            }
            string legacy = $"{table.Key}_{columns[0]}";
            foreach (var index in indexes)
            {
                if (!index.Key.Unique && index.Key.Index.Equals(legacy, StringComparison.OrdinalIgnoreCase)
                    && index.Count() == 1 && string.Equals(index.First().Column, columns[0], StringComparison.OrdinalIgnoreCase))
                {
                    pending.Add((table.Key, index.Key.Index));
                }
            }
        }
        return pending;
    }

    /// <summary>Detects optional catalog columns used to exclude invisible or ignored indexes.</summary>
    /// <param name="command">Catalog command enlisted in the caller's transaction.</param>
    /// <returns>A predicate supported by this MySQL or MariaDB version.</returns>
    private static string VisibilityFilter(IDbCommand command)
    {
        command.CommandText = """
            SELECT column_name FROM information_schema.columns
            WHERE table_schema = 'information_schema' AND table_name = 'STATISTICS'
              AND column_name IN ('IGNORED', 'IS_VISIBLE')
            """;
        return command.ExecuteScalar()?.ToString()?.ToUpperInvariant() switch
        {
            "IGNORED" => "IGNORED = 'NO'",
            "IS_VISIBLE" => "IS_VISIBLE = 'YES'",
            _ => "1 = 1"
        };
    }

    /// <summary>Removes covered keys during creation or an explicit upgrade with constraints enabled.</summary>
    /// <param name="db">Open database outside the application transaction for providers with implicit DDL commits.</param>
    internal static void Apply(GXDbConnection db)
    {
        foreach (var (table, index) in Pending(db))
        {
            // Both identifiers were matched against the fixed AMI names above.
            string sql = db.DatabaseType switch
            {
                DatabaseType.MySQL or DatabaseType.MariaDB => $"DROP INDEX `{index}` ON `{table}`",
                DatabaseType.MSSQL => $"DROP INDEX [{index}] ON [{table}]",
                DatabaseType.SqLite => $"DROP INDEX main.\"{index}\"",
                _ => $"DROP INDEX \"{index}\""
            };
            try
            {
                db.ExecuteNonQuery(sql);
            }
            catch (GXDatabaseException)
            {
                // A concurrent host may already have removed the same index.
                if (Pending(db).Contains((table, index)))
                {
                    throw;
                }
            }
            finally
            {
                db.SchemaCache.Clear();
            }
        }
    }
}
