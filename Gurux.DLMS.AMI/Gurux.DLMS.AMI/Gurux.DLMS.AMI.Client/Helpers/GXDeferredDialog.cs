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

using Gurux.UI.Components;
using Gurux.DLMS.AMI.Client.Internal;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Gurux.DLMS.AMI.Client.Helpers;

/// <summary>Displays the shared dialog while preserving the editing lifetime during background refreshes.</summary>
public class GXDeferredDialog : GXDialog, IAsyncDisposable
{
    /// <summary>Resolves the application notifier and authorized menu storage for this dialog's lifetime.</summary>
    [Inject]
    protected IServiceProvider DialogServices { get; set; } = default!;

    /// <summary>Defers page refresh callbacks until all dialogs have closed.</summary>
    private IAsyncDisposable? _uiUpdates;
    /// <summary>Defers ordinary menu replacements that could dispose the dialog's containing tab.</summary>
    private IAsyncDisposable? _menuUpdates;
    /// <summary>Prevents repeated disposal from releasing either scope twice.</summary>
    private int _disposeStarted;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        _uiUpdates = (DialogServices.GetService<IGXNotifier>() as GXAmiNotifierService)?.DeferDialogUpdates();
        _menuUpdates = DialogServices.GetService<IAmiMenuStorage>()?.DeferMenuUpdates();
    }

    /// <summary>Closes browser dialog behavior before releasing pending menu and UI refreshes.</summary>
    /// <returns>A task completing after dialog cleanup and both notification deferrals have been released.</returns>
    public new async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            return;
        }
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            try
            {
                if (_menuUpdates != null)
                {
                    await _menuUpdates.DisposeAsync();
                }
            }
            finally
            {
                if (_uiUpdates != null)
                {
                    await _uiUpdates.DisposeAsync();
                }
            }
        }
    }
}
