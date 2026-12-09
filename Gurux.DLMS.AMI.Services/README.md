# Gurux.DLMS.AMI.Services

Gurux.DLMS.AMI.Services defines the shared service contracts used by **Gurux DLMS AMI v4**, an Advanced Metering Infrastructure application for working with DLMS/COSEM meters.

The library allows AMI components and extension modules to use common services through interfaces without depending directly on their implementations. It contains service interfaces and data models; the AMI host or an extension module provides the actual functionality.

## What is it used for?

- **Atomic module operations:** commit participating repository changes, history and module-owned metadata together through `IGXAmiAtomicOperation`.
- **Agent task results:** validate allocation claims, reload creator permissions and commit module receipts through `IGXAmiTaskResults` and a queue-bound `GXAmiTaskResultContract`.
- **Database access:** read and modify application data, manage tables, and work with transactions through `IGXDatabase`.
- **Query descriptions:** describe selected columns, filters, joins, ordering, and pagination without referencing the host's ORM directly.
- **Notifications:** integrate email, SMS, and MQTT message delivery.
- **HTTP access:** request public content through the host's HTTP proxy and its network and caching policies.
- **Geolocation:** obtain an approximate location for an IP address through an optional provider.
- **QR functionality:** integrate QR image generation and phone approval for login through optional modules.
- **Module integration:** receive SQL command notifications and clean up module-owned user-group references during deletion.

For example, an extension module can send an email through `IGXAmiEmailSender` or query its data through `IGXDatabase`, while the host supplies the configured service implementation.

## Project structure

| Location | Contents |
| --- | --- |
| Project root | Communication, HTTP proxy, geolocation, and QR service contracts |
| `Database/` | Database interface, query descriptions, SQL events, and membership lifecycle contract |

Most contracts use the `Gurux.DLMS.AMI.Services` and `Gurux.DLMS.AMI.Services.Database` namespaces. The QR contracts use `Gurux.DLMS.AMI.Module`.

## Using the library

Reference this project or the `Gurux.DLMS.AMI.Services` NuGet package from an AMI component or extension module. Obtain the required service implementation through the AMI host's integration mechanism. Optional capabilities require a module that provides the corresponding service.

This is a class library, so it does not run as a standalone application. The project targets **.NET 10** and generates XML API documentation when built.

To build from this directory with the .NET 10 SDK:

```sh
dotnet build Gurux.DLMS.AMI.Services.csproj
```

## Shared module persistence

`GXModuleOperation`, `GXModuleStorage` and `IGXAmiModuleStorage` are defined in the `Gurux.DLMS.AMI.Services` namespace and assembly. Shared keeps only the property conversion rules: `GXModuleSettings.DataPropertyPrefix` and `GXModuleSettings.IsDataProperty`. The server implements database persistence and provider-specific schema handling. This dependency direction lets Shared convert module settings without referencing Services.

Use `IGXAmiModuleStorage` for durable batch mappings, submission metadata and committed receipts. `GXModuleOperation` is scoped by `ModuleId`, `Kind` and the caller's `OperationId`; its `OwnerId` and immutable request `Fingerprint` bind retries to the original operation. `SchemaVersion` versions the module's nonsecret JSON `Data`. `State`, `CorrelationId`, `ParentId` and `SearchText` support queue projection, duplicate detection, receipt fan-out and SQL filtering without a new table for each module.

Call `InitializeAsync` before starting an `IGXAmiAtomicOperation`. Save an operation inside the same atomic callback as its participating repository mutations. Reuse the stored `ConcurrencyStamp` when updating; a missing or stale stamp rejects the update. Identical request retries should return the existing result after checking current resource permissions. Device task state remains authoritative for queued device work. Expired receipts no longer authorize recovery and are purged during initialization.

Use existing `GXModule.Properties` for small, infrequently changed configuration collections such as providers and customer assignments. `ReadPropertiesAsync` and `SavePropertyAsync` reserve names beginning with `$data.`, encrypt the complete JSON value through the host cryptographic service and update one property at a time. Property writes require the current atomic operation and the expected concurrency stamp. The ordinary settings converter, editor and reconciliation path hide and preserve these records. Keep host encryption keys available across restarts and server instances.

The storage service is a trusted server boundary, not a public authorization endpoint. Modules still validate the authenticated owner, resource access and payload schema. Store hashed public tracking credentials instead of plaintext tokens. Submission repositories that need filtered counts or fan-out may query shared operation rows through the host ORM, retaining their serializable metadata transactions. Private source files and external publication remain outside database atomicity.

Existing clock batches, import receipts, catalog runs, token groups, providers, customer assignments and script/profile submissions are imported without changing their public identifiers. Legacy mappings are retained only to read existing installations; new installations do not create those module tables. Shared metadata survives ordinary uninstall and data-only cleanup. Explicit full data-and-table cleanup removes only the selected module's shared records and never drops the shared tables.

## More information

- [Gurux DLMS AMI](https://www.gurux.fi/Gurux.DLMS.AMI4)
- [Gurux DLMS AMI v4 source repository](https://github.com/gurux/gurux.dlms.ami4)

## License

This software is available under either of the following licenses:

- **Open-source license:** GNU General Public License, version 2 only
  (GPL-2.0-only). See [LICENSE](../LICENSE) for the full license text.
- **Commercial license:** Available from Gurux Ltd under a separate
  written agreement. This option allows use under the terms of that
  agreement instead of GPL-2.0-only.

A valid commercial license is required to use the commercial licensing
option. See [Gurux Commercial License Notice](../LICENSES/LicenseRef-Gurux-Commercial.txt).

For commercial licensing inquiries, [contact Gurux Ltd](https://www.gurux.fi/).
