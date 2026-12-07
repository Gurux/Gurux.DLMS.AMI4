# --------------------------------------------------------------------------
# Gurux Ltd
#
# Copyright (c) Gurux Ltd.
#
# This file is part of Gurux Device Framework.
#
# Commit: $Format:%H$
# Date:   $Format:%cI$
#
# This software is available under either of the following licenses:
#
# 1. GNU General Public License, version 2 only (GPL-2.0-only).
#    See the LICENSE file included with this distribution.
#
# 2. A commercial license granted by Gurux Ltd under a separate written
#    agreement. Use under this option requires a valid commercial license
#    and is governed by the terms of that agreement.
#
# If you have not obtained a commercial license from Gurux Ltd,
# use of this software is governed by GPL-2.0-only.
#
# Commercial licensing: https://www.gurux.fi/
#
# SPDX-License-Identifier: GPL-2.0-only OR LicenseRef-Gurux-Commercial
# --------------------------------------------------------------------------

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../scripts/agent-compose-release.ps1"
$version = '4.1.2611.1001'
$digest = 'sha256:' + ('a' * 64)
$value = New-AgentComposeMetadata -Version $version -Digest $digest
if (-not $value.compose.maintenanceRequired -or $value.compose.containsWasm -or $null -ne $value.compose.rollbackCompatibleFrom)
{
    throw 'An unaudited agent release must require maintenance and contain no AMI browser.'
}
if ($value.compose.images.agent -cne "gurux/dlms-ami-agent@$digest")
{
    throw 'The agent image must use an immutable official registry digest.'
}
$value = New-AgentComposeMetadata -Version $version -Digest $digest -RollbackCompatibleFrom '[4.1.2611.1,4.1.2611.1001]'
if ($value.compose.maintenanceRequired)
{
    throw 'An audited bounded range must enable compatible agent updates.'
}
foreach ($bad in @('latest', '*', 'sha256:abc'))
{
    $rejected = $false
    try { New-AgentComposeMetadata -Version $version -Digest $bad | Out-Null } catch { $rejected = $true }
    if (-not $rejected)
    {
        throw 'Mutable or malformed image references must be rejected.'
    }
}
Write-Host 'PASS immutable agent Compose metadata and audited rollback policy.'
