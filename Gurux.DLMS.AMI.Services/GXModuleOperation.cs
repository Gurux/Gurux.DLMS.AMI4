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

using Gurux.Service.Orm.Common;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.Serialization;

namespace Gurux.DLMS.AMI.Services
{
    /// <summary>
    /// Stores module-owned operation metadata and committed receipts in the host transaction.
    /// </summary>
    [Description("Module-owned operation metadata and committed receipts.")]
    [DataContract(Name = nameof(GXModuleOperation)), Serializable]
    [IndexCollection(true, nameof(ModuleId), nameof(Kind), nameof(OperationId))]
    public class GXModuleOperation : IUnique<string>
    {
        /// <summary>
        /// Stable storage key derived from the module, operation kind and caller identifier.
        /// </summary>
        [DataMember, StringLength(64), IsRequired, Index(Unique = true)]
        public string Id { get; set; } = "";

        /// <summary>
        /// Module owning the operation and its versioned data.
        /// </summary>
        [DataMember, StringLength(64), IsRequired, Index(false)]
        public string ModuleId { get; set; } = "";

        /// <summary>
        /// Module-defined operation category, such as a batch, receipt or submission.
        /// </summary>
        [DataMember, StringLength(64), IsRequired]
        public string Kind { get; set; } = "";

        /// <summary>
        /// Caller-generated identifier retained across retries.
        /// </summary>
        [DataMember, StringLength(128), IsRequired]
        public string OperationId { get; set; } = "";

        /// <summary>
        /// Authenticated owner whose permissions must be checked before using the result.
        /// </summary>
        [DataMember, StringLength(512), IsRequired, Index(false)]
        public string OwnerId { get; set; } = "";

        /// <summary>
        /// Stable request fingerprint used to reject conflicting retries.
        /// </summary>
        [DataMember, StringLength(64)]
        public string Fingerprint { get; set; } = "";

        /// <summary>
        /// Module-defined correlation or duplicate-detection key independent of the immutable request fingerprint.
        /// </summary>
        [DataMember, StringLength(128), Index(false)]
        public string? CorrelationId { get; set; }

        /// <summary>
        /// Caller identifier of a parent operation in the same module, such as a receipt's submission.
        /// </summary>
        [DataMember, StringLength(128), Index(false)]
        public string? ParentId { get; set; }

        /// <summary>
        /// Nonsecret module-supplied display metadata used for server-side substring filtering.
        /// </summary>
        [DataMember]
        public string? SearchText { get; set; }

        /// <summary>
        /// Version of the module-defined JSON data contract.
        /// </summary>
        [DataMember]
        public int SchemaVersion { get; set; } = 1;

        /// <summary>
        /// Module-defined execution state; device task state remains authoritative for queued work.
        /// </summary>
        [DataMember, StringLength(64)]
        public string State { get; set; } = "";

        /// <summary>
        /// Nonsecret JSON containing operation settings, item mappings or the committed response.
        /// </summary>
        [DataMember]
        public string Data { get; set; } = "{}";

        /// <summary>
        /// UTC creation time used for deterministic operation paging.
        /// </summary>
        [DataMember, Index(false)]
        public DateTimeOffset Created { get; set; }

        /// <summary>
        /// UTC time of the latest successful update.
        /// </summary>
        [DataMember]
        public DateTimeOffset? Updated { get; set; }

        /// <summary>
        /// Optional recovery deadline; expired receipts must not authorize further work.
        /// </summary>
        [DataMember, Index(false)]
        public DateTimeOffset? Expires { get; set; }

        /// <summary>
        /// Optimistic concurrency token assigned by the host storage service.
        /// </summary>
        [DataMember, StringLength(36), ConcurrencyCheck]
        public string? ConcurrencyStamp { get; set; }
    }
}
