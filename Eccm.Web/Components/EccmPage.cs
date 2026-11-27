using Eccm.Web.Auth;
using Eccm.Web.Data;
using Eccm.Web.Services;
using Microsoft.AspNetCore.Components;

namespace Eccm.Web.Components;

/// <summary>Base for every ECCM page: loads the per-circuit <see cref="Workspace"/>, follows the top-bar scope,
/// and gives pages one place for errors.</summary>
public abstract class EccmPage : ComponentBase, IDisposable
{
    [Inject] protected Workspace Ws { get; set; } = default!;
    [Inject] protected ViewScope Vs { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected Toaster Toast { get; set; } = default!;
    [Inject] protected EccmRepository Repo { get; set; } = default!;

    protected bool Loading { get; private set; } = true;
    protected string? Error { get; set; }
    protected UserAccess Ua => Ws.User;
    protected DateTime Today => Ws.Today;

    protected override async Task OnInitializedAsync()
    {
        Vs.Changed += OnScopeChanged;
        await RunAsync(async () =>
        {
            await Ws.EnsureAsync();
            if (Ws.Error is not null) throw new InvalidOperationException(Ws.Error);
            await LoadAsync();
        });
        Loading = false;
    }

    /// <summary>Page data beyond the workspace (called once, and again by <see cref="ReloadAsync"/>).</summary>
    protected virtual Task LoadAsync() => Task.CompletedTask;

    protected async Task ReloadAsync(bool workspaceToo = true)
    {
        if (workspaceToo) Ws.Invalidate();
        await RunAsync(async () => { await Ws.EnsureAsync(force: workspaceToo); await LoadAsync(); });
        StateHasChanged();
    }

    /// <summary>Runs an action and shows any failure as the page error and a toast.</summary>
    protected async Task<bool> RunAsync(Func<Task> action)
    {
        try
        {
            await action();
            Error = null;
            return true;
        }
        catch (Exception ex)
        {
            Error = ex is Microsoft.Data.SqlClient.SqlException sql && sql.Number == 208
                ? $"{ex.Message} - run sql\\05_eccm_app_schema.sql in AmSpecApps first."
                : ex.Message;
            Toast.Show(Error, error: true);
            return false;
        }
    }

    protected virtual void OnScopeChanged() => InvokeAsync(async () => { await OnScopeChangedAsync(); StateHasChanged(); });
    protected virtual Task OnScopeChangedAsync() => Task.CompletedTask;

    protected void Go(string url) => Nav.NavigateTo(url);

    public virtual void Dispose() => Vs.Changed -= OnScopeChanged;
}
