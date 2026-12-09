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

using System.Data.Common;
using System.Text.RegularExpressions;

namespace Gurux.DLMS.AMI.Server.Services;

/// <summary>Widens shared module JSON columns on MySQL providers to hold the host's accepted payload sizes.</summary>
internal static class GXModuleStorageSchema
{
    /// <summary>Gets the localized error for invalid module storage schema metadata.</summary>
    private static string Conflict => Properties.Resources.ResourceManager.GetString("ModuleStorageConflict") ?? Properties.Resources.Error;

    /// <summary>Prepares common module columns without enlisting provider DDL in an application transaction.</summary>
    /// <param name="connection">Open physical database connection; other providers require no widening.</param>
    /// <param name="operationTable">ORM-mapped common operation table.</param>
    /// <param name="propertyTable">ORM-mapped common property table, when installed.</param>
    /// <param name="token">Cancels schema inspection or widening.</param>
    /// <returns>Completes once installed shared module columns have sufficient capacity.</returns>
    internal static async Task EnsureAsync(DbConnection connection, string operationTable, string propertyTable, CancellationToken token)
    {
        if (connection.GetType().Name is not ("MySqlConnection" or "MariaDbConnection"))
        {
            return;
        }
        ValidateIdentifier(operationTable);
        ValidateIdentifier(propertyTable);
        await EnsureColumnAsync(connection, operationTable, "Data", token);
        await EnsureColumnAsync(connection, operationTable, "SearchText", token);
        await using var inspect = connection.CreateCommand();
        inspect.CommandText = "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table";
        AddParameter(inspect, "@table", propertyTable);
        if (Convert.ToInt64(await inspect.ExecuteScalarAsync(token), System.Globalization.CultureInfo.InvariantCulture) != 0)
        {
            await EnsureColumnAsync(connection, propertyTable, "Value", token);
        }
    }

    /// <summary>Widens one text column while preserving its existing character set, collation and nullability.</summary>
    /// <param name="connection">Open MySQL or MariaDB connection outside any host transaction.</param>
    /// <param name="tableName">Validated mapped table name.</param>
    /// <param name="columnName">Fixed shared module column name.</param>
    /// <param name="token">Cancels inspection or widening.</param>
    /// <returns>Completes after the column is confirmed or widened to LONGTEXT.</returns>
    private static async Task EnsureColumnAsync(DbConnection connection, string tableName, string columnName, CancellationToken token)
    {
        await using var inspect = connection.CreateCommand();
        inspect.CommandText = "SELECT DATA_TYPE, CHARACTER_SET_NAME, COLLATION_NAME, IS_NULLABLE FROM information_schema.COLUMNS " +
            "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND COLUMN_NAME = @column";
        AddParameter(inspect, "@table", tableName);
        AddParameter(inspect, "@column", columnName);
        string characterSet;
        string collation;
        string nullability;
        await using (var reader = await inspect.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token))
            {
                throw new InvalidDataException(Conflict);
            }
            if (string.Equals(reader.GetString(0), "longtext", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (reader.IsDBNull(1) || reader.IsDBNull(2) || reader.IsDBNull(3))
            {
                throw new InvalidDataException(Conflict);
            }
            characterSet = reader.GetString(1);
            collation = reader.GetString(2);
            string nullable = reader.GetString(3);
            if (nullable is not ("YES" or "NO"))
            {
                throw new InvalidDataException(Conflict);
            }
            nullability = nullable == "YES" ? "NULL" : "NOT NULL";
        }
        ValidateIdentifier(characterSet);
        ValidateIdentifier(collation);
        await using var upgrade = connection.CreateCommand();
        upgrade.CommandText = "ALTER TABLE `" + tableName + "` MODIFY COLUMN `" + columnName +
            "` LONGTEXT CHARACTER SET " + characterSet + " COLLATE " + collation + " " + nullability;
        await upgrade.ExecuteNonQueryAsync(token);
    }

    /// <summary>Restricts schema identifiers to characters that can be interpolated safely in provider DDL.</summary>
    /// <param name="value">Mapped table, server character set or server collation identifier.</param>
    /// <exception cref="InvalidDataException">The schema identifier contains unsupported characters.</exception>
    private static void ValidateIdentifier(string value)
    {
        if (!Regex.IsMatch(value, "\\A[A-Za-z0-9_]+\\z", RegexOptions.CultureInvariant))
        {
            throw new InvalidDataException(Conflict);
        }
    }

    /// <summary>Adds a provider-created parameter for a schema metadata lookup.</summary>
    /// <param name="command">Inspection command.</param>
    /// <param name="name">Fixed parameter name.</param>
    /// <param name="value">Exact mapped table or column name.</param>
    private static void AddParameter(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
