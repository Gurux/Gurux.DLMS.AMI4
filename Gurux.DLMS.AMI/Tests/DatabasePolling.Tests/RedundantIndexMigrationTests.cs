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

using Gurux.DLMS.AMI.Db;
using Gurux.DLMS.AMI.Server.Repository;
using Gurux.DLMS.AMI.Server.Services;
using Gurux.Service.Orm.Common;
using Gurux.Service.Orm.Common.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Gurux.DLMS.AMI.Client.Testing;

/// <summary>Exercises the upgrade against physical indexes without modifying application databases.</summary>
[TestClass]
public sealed class RedundantIndexMigrationTests
{
    /// <summary>Checks that foreign keys and unrelated indexes survive a repeated upgrade on an empty test schema.</summary>
    /// <param name="provider">Database engine used to inspect and remove the index.</param>
    /// <param name="variable">Environment variable identifying a dedicated empty schema, or null for in-memory SQLite.</param>
    /// <returns>A task that completes after the fixture tables are removed.</returns>
    [TestMethod]
    [DataRow(DatabaseType.SqLite, null)]
    [DataRow(DatabaseType.MySQL, "AMI_INDEX_TEST_MARIA")]
    [DataRow(DatabaseType.MySQL, "AMI_INDEX_TEST_MYSQL")]
    [DataRow(DatabaseType.PostgreSQL, "AMI_INDEX_TEST_POSTGRES")]
    [DataRow(DatabaseType.MSSQL, "AMI_INDEX_TEST_MSSQL")]
    [DataRow(DatabaseType.Oracle, "AMI_INDEX_TEST_ORACLE")]
    public async Task KeepsForeignKeyAndUniqueConstraint(DatabaseType provider, string? variable)
    {
        string? settings = variable == null ? "Data Source=:memory:;Foreign Keys=True" : Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(settings))
        {
            Assert.Inconclusive(variable ?? nameof(settings));
        }
        var factory = new SqlConnectionFactory(provider, settings);
        await using var db = await factory.GetConnectionAsync();
        db.ExecuteNonQuery("CREATE TABLE IndexTestParent (Id INT PRIMARY KEY)");
        try
        {
            db.ExecuteNonQuery(provider == DatabaseType.SqLite
                ? "CREATE TABLE GXObject (Device INT NOT NULL REFERENCES IndexTestParent(Id), Template INT NOT NULL)"
                : "CREATE TABLE GXObject (Device INT NOT NULL, Template INT NOT NULL)");
            try
            {
                db.ExecuteNonQuery("CREATE INDEX gxobject_device ON GXObject(Device)");
                db.ExecuteNonQuery("CREATE INDEX custom_template ON GXObject(Template)");
                db.ExecuteNonQuery("CREATE UNIQUE INDEX reverse_key ON GXObject(Template, Device)");
                Assert.IsEmpty(GXRedundantIndexMigration.Pending(db));
                db.ExecuteNonQuery(provider is DatabaseType.MySQL or DatabaseType.MSSQL
                    ? "DROP INDEX reverse_key ON GXObject" : "DROP INDEX reverse_key");
                db.ExecuteNonQuery("CREATE UNIQUE INDEX object_pair ON GXObject(Device, Template)");
                if (provider != DatabaseType.SqLite)
                {
                    db.ExecuteNonQuery("ALTER TABLE GXObject ADD CONSTRAINT fk_device FOREIGN KEY(Device) REFERENCES IndexTestParent(Id)");
                }
                db.ExecuteNonQuery("INSERT INTO IndexTestParent VALUES (1)");
                db.ExecuteNonQuery("INSERT INTO GXObject VALUES (1, 2)");
                using (var transaction = db.BeginTransaction())
                {
                    Assert.HasCount(1, GXRedundantIndexMigration.Pending(db, transaction));
                    transaction.Commit();
                }
                GXRedundantIndexMigration.Apply(db);
                GXRedundantIndexMigration.Apply(db);
                Assert.IsEmpty(GXRedundantIndexMigration.Pending(db));
                Assert.AreEqual(1, db.ExecuteScalar<int>("SELECT COUNT(*) FROM GXObject"));
                Assert.Throws<Exception>(() => db.ExecuteNonQuery("INSERT INTO GXObject VALUES (9, 3)"));
                Assert.Throws<Exception>(() => db.ExecuteNonQuery("INSERT INTO GXObject VALUES (1, 2)"));
                db.ExecuteNonQuery("CREATE INDEX gxobject_device ON GXObject(Device)");
                Assert.HasCount(1, GXRedundantIndexMigration.Pending(db));
            }
            finally
            {
                db.ExecuteNonQuery("DROP TABLE GXObject");
            }
        }
        finally
        {
            db.ExecuteNonQuery("DROP TABLE IndexTestParent");
        }
    }

    /// <summary>Previews all historical names through the updates page repository before removing any indexes.</summary>
    /// <returns>A task that completes after verifying the preview and the resulting catalog.</returns>
    [TestMethod]
    public async Task PreviewsAllLegacyIndexesWithoutChangingThem()
    {
        var factory = new SqlConnectionFactory(DatabaseType.SqLite,
            $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
        await using var db = await factory.GetConnectionAsync();
        Type[] models =
        [
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Module.GXModuleProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Agent.GXAgentVersion),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Workflow.GXWorkflowProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Script.GXScriptTemplateRelease),
            typeof(Gurux.DLMS.AMI.Services.GXModuleOperation),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Module.GXModuleVersion),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Script.GXScriptDependency),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Notification.GXNotificationProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Device.GXDeviceGroupProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Device.GXDeviceProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.History.GXChangeHistoryItem),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.GXObject),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.GXLocalizedResource),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.GXObjectProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.GXAttributeProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Trigger.GXTriggerProperty),
            typeof(Gurux.DLMS.AMI.Shared.DTOs.Script.GXScriptProperty),
        ];
        foreach (var model in models)
        {
            string table = model.Name;
            var key = model.GetCustomAttributes(typeof(IndexCollectionAttribute), false)
                .Cast<IndexCollectionAttribute>().Single(index => index.Unique);
            string columns = string.Join(", ", key.Columns.Select(name => $"\"{name}\""));
            string fields = string.Join(", ", key.Columns.Select(name => $"\"{name}\" TEXT"));
            db.ExecuteNonQuery($"""
                CREATE TABLE {table} ({fields});
                CREATE INDEX {table}_{key.Columns[0]} ON {table} ("{key.Columns[0]}");
                CREATE UNIQUE INDEX {table}_pair ON {table} ({columns});
                """);
        }
        var repository = new ConfigurationRepository(factory, null!, null!, null!);
        var changes = await repository.GetTableChangesAsync();
        var pending = GXRedundantIndexMigration.Pending(db);
        Assert.HasCount(17, pending);
        foreach (var (table, index) in pending)
        {
            var change = changes.Single(item => item.TableName == table);
            Assert.IsTrue(change.Changes.Any(message => message.Contains(index, StringComparison.Ordinal)));
        }
        GXRedundantIndexMigration.Apply(db);
        Assert.IsEmpty(GXRedundantIndexMigration.Pending(db));
        Assert.AreEqual(17, db.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_schema WHERE type = 'index'"));
    }

    /// <summary>Reproduces the SQL Server advisor finding for the workflow property lookup.</summary>
    /// <returns>A task that completes after checking both physical index names in the test catalog.</returns>
    [TestMethod]
    public async Task RemovesOnlyWorkflowLookupOnSqlServer()
    {
        const string variable = "AMI_INDEX_TEST_MSSQL";
        var settings = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(settings))
        {
            Assert.Inconclusive(variable);
        }
        var factory = new SqlConnectionFactory(DatabaseType.MSSQL, settings);
        await using var db = await factory.GetConnectionAsync();
        db.ExecuteNonQuery("CREATE TABLE dbo.GXWorkflowProperty (Workflow uniqueidentifier, Module uniqueidentifier, Name nvarchar(128))");
        try
        {
            db.ExecuteNonQuery("CREATE INDEX gxworkflowproperty_workflow ON dbo.GXWorkflowProperty(Workflow)");
            db.ExecuteNonQuery("CREATE UNIQUE INDEX gxworkflowproperty_workflow_name ON dbo.GXWorkflowProperty(Workflow, Name)");
            Assert.Contains(("GXWorkflowProperty", "gxworkflowproperty_workflow"), GXRedundantIndexMigration.Pending(db));
            GXRedundantIndexMigration.Apply(db);
            GXRedundantIndexMigration.Apply(db);
            const string query = "SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.GXWorkflowProperty')";
            Assert.AreEqual(0, db.ExecuteScalar<int>(query + " AND name = 'gxworkflowproperty_workflow'"));
            Assert.AreEqual(1, db.ExecuteScalar<int>(query + " AND name = 'gxworkflowproperty_workflow_name' AND is_unique = 1"));
        }
        finally
        {
            db.ExecuteNonQuery("DROP TABLE dbo.GXWorkflowProperty");
        }
    }

    /// <summary>Rejects partial keys, wider indexes, unique candidates and indexes outside the migration list.</summary>
    /// <returns>A task that completes when the in-memory catalog checks finish.</returns>
    [TestMethod]
    public async Task PreservesNonEquivalentIndexes()
    {
        var factory = new SqlConnectionFactory(DatabaseType.SqLite, "Data Source=:memory:");
        await using var db = await factory.GetConnectionAsync();
        db.ExecuteNonQuery("""
            CREATE TABLE GXObject (Device INT, Template INT);
            CREATE INDEX gxobject_device ON GXObject(Device);
            CREATE UNIQUE INDEX filtered ON GXObject(Device, Template) WHERE Template IS NOT NULL;
            CREATE TABLE GXAgentVersion (Agent INT, Number INT);
            CREATE INDEX gxagentversion_agent ON GXAgentVersion(Agent, Number);
            CREATE UNIQUE INDEX agent_pair ON GXAgentVersion(Agent, Number);
            CREATE TABLE GXModuleProperty (Module INT, Name TEXT);
            CREATE UNIQUE INDEX gxmoduleproperty_module ON GXModuleProperty(Module);
            CREATE UNIQUE INDEX module_pair ON GXModuleProperty(Module, Name);
            CREATE TABLE Unrelated (Device INT, Template INT);
            CREATE INDEX unrelated_device ON Unrelated(Device);
            CREATE UNIQUE INDEX other_pair ON Unrelated(Device, Template);
            """);
        Assert.IsEmpty(GXRedundantIndexMigration.Pending(db));
    }
}
