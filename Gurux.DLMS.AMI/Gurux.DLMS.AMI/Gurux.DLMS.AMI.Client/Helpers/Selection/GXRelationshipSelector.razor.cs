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

using Gurux.UI.Components.Selection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web.Virtualization;

namespace Gurux.DLMS.AMI.Client.Helpers.Selection;

/// <summary>Adapts the shared item selector to AMI authorization and shared editor form state.</summary>
/// <typeparam name="TItem">The AMI relationship record returned by the owning editor's provider.</typeparam>
public partial class GXRelationshipSelector<TItem> : IDisposable
{

    /// <summary>Returns the authoritative relationship saved by the containing editor.</summary>
    [Parameter, EditorRequired]
    public Func<IList<TItem>> SelectedItems { get; set; } = default!;
    /// <summary>Extracts the stable persisted identity of a row.</summary>
    [Parameter, EditorRequired]
    public Func<TItem, object> ItemKey { get; set; } = default!;
    /// <summary>Executes the typed, filtered and bounded endpoint query.</summary>
    [Parameter, EditorRequired]
    public Func<GXRelationshipQuery<TItem>, ValueTask<ItemsProviderResult<TItem>>> ItemsProvider { get; set; } = default!;
    /// <summary>Renders the existing record details alongside the checkbox.</summary>
    [Parameter, EditorRequired]
    public RenderFragment<TItem> ItemContent { get; set; } = default!;
    /// <summary>Renders endpoint-specific controls in the table filter row, applying to both result segments.</summary>
    [Parameter]
    public RenderFragment? FilterContent { get; set; }
    /// <summary>Renders the wrapper's bulk-action menu entries inside the shared menu control.</summary>
    [Parameter]
    public RenderFragment? ButtonContent { get; set; }
    /// <summary>Gets or sets whether the containing editor prevents relationship mutation.</summary>
    [Parameter]
    public bool Disabled { get; set; }
    /// <summary>Gets or sets whether callbacks, rather than this component, mutate the relationship.</summary>
    [Parameter]
    public bool OwnerMutates { get; set; }
    /// <summary>Adds records when explicit owner mutation is enabled.</summary>
    [Parameter]
    public EventCallback<IEnumerable<TItem>> OnAdded { get; set; }
    /// <summary>Removes records when explicit owner mutation is enabled.</summary>
    [Parameter]
    public EventCallback<IEnumerable<TItem>> OnRemoved { get; set; }
    /// <summary>Identifies the owning edit model and relationship whose changes enable the Save command.</summary>
    [Parameter]
    public FieldIdentifier? RelationshipField { get; set; }
    /// <summary>Receives the containing form when a standalone collection has no explicit relationship owner.</summary>
    [CascadingParameter]
    private EditContext? FormContext { get; set; }
    /// <summary>Gets or sets the table page size, defaulting to the supported 20-row option and retaining dropdown changes.</summary>
    [Parameter]
    public int PageSize { get; set; } = 20;
    /// <summary>Gets the last accepted combined matching count.</summary>
    public int TotalCount => _selector?.TotalCount ?? 0;

    /// <summary>References the reusable selector's initialization and refresh API.</summary>
    private GXItemSelector<TItem>? _selector;
    /// <summary>Tracks the administrator's explicitly requested all-users endpoint scope.</summary>
    private bool _showAllUsers;
    /// <summary>Defers the scope refresh until the updated parameters reach the shared selector.</summary>
    private bool _refreshScope;

    /// <summary>Gets the existing shared context for the owning model, falling back to the containing form.</summary>
    private EditContext? SelectionEditContext => RelationshipField is { } relationshipField ? GXEditContexts.For(relationshipField.Model) : FormContext;

    /// <summary>Captures defaults loaded by the owning AMI editor and loads the first page.</summary>
    /// <returns>The completion of the shared selector's initialization.</returns>
    public Task InitializeAsync() => _selector?.InitializeAsync() ?? Task.CompletedTask;

    /// <summary>Restarts paging after filters or external relationship changes.</summary>
    /// <returns>The completion of the shared selector's refresh.</returns>
    public Task RefreshDataAsync() => _selector?.RefreshDataAsync() ?? Task.CompletedTask;

    /// <summary>Changes the administrator's endpoint scope and refreshes the first page.</summary>
    /// <param name="args">The requested checkbox value.</param>
    /// <returns>A completed task; the scoped query runs after the updated parameters render.</returns>
    private Task SetAllUsersAsync(ChangeEventArgs args)
    {
        _showAllUsers = args.Value is true;
        _refreshScope = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_refreshScope)
        {
            _refreshScope = false;
            await RefreshDataAsync();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _selector?.Dispose();
}
