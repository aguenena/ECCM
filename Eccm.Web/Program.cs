using Eccm.Web.Auth;
using Eccm.Web.Components;
using Eccm.Web.Data;
using Eccm.Web.Endpoints;
using Eccm.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;

var builder = WebApplication.CreateBuilder(args);
var authMode = builder.Configuration["Eccm:AuthMode"] ?? "Entra";

// ------------------------------------------------------------------ authentication
if (authMode.Equals("Dev", StringComparison.OrdinalIgnoreCase))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Eccm:AuthMode = Dev is only allowed in the Development environment.");
    builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, _ => { });
}
else
{
    // Entra ID (tenant AmSpec). App registration "ECCM Web": web redirect https://<host>/signin-oidc,
    // token configuration -> groups claim (security groups), or app roles ECCM.User / ECCM.Admin.
    builder.Services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
        .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"));

    // ECCM 0.2.0: Admin > Sign-in log (eccm.log_sign_in) - successful and failed Entra sign-ins
    builder.Services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, o =>
    {
        o.Events ??= new OpenIdConnectEvents();
        var tokenValidated = o.Events.OnTokenValidated;
        o.Events.OnTokenValidated = async ctx =>
        {
            if (tokenValidated is not null) await tokenValidated(ctx);
            await ctx.HttpContext.RequestServices.GetRequiredService<SignInLog>().WriteAsync(ctx.HttpContext, ctx.Principal, "SIGN_IN");
        };
        var remoteFailure = o.Events.OnRemoteFailure;
        o.Events.OnRemoteFailure = async ctx =>
        {
            await ctx.HttpContext.RequestServices.GetRequiredService<SignInLog>()
                     .WriteAsync(ctx.HttpContext, "unknown", null, "FAILED", ctx.Failure?.Message);
            if (remoteFailure is not null) await remoteFailure(ctx);
        };
    });
}

builder.Services.AddMemoryCache();
builder.Services.AddTransient<IClaimsTransformation, EccmClaimsTransformation>();
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(EccmRoles.UserPolicy, p => p.RequireAuthenticatedUser().RequireRole(EccmRoles.User, EccmRoles.Admin));
    o.AddPolicy(EccmRoles.AdminPolicy, p => p.RequireAuthenticatedUser().RequireRole(EccmRoles.Admin));
    o.AddPolicy(EccmRoles.SystemAdminPolicy, p => p.RequireAuthenticatedUser().RequireRole(EccmRoles.SystemAdmin));
    o.AddPolicy(EccmRoles.SelfPolicy, p => p.RequireAuthenticatedUser());
    o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});
builder.Services.AddCascadingAuthenticationState();

// ------------------------------------------------------------------ app services
builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<EccmClock>();
builder.Services.AddSingleton<BlobStore>();
builder.Services.AddSingleton<EligibilityService>();
builder.Services.AddScoped<EccmRepository>();
builder.Services.AddScoped<ShipmentRepository>();
builder.Services.AddScoped<AdminRepository>();
builder.Services.AddScoped<RolloutRepository>();
builder.Services.AddScoped<AdminLogRepository>();
builder.Services.AddSingleton<SignInLog>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<ViewScope>();
builder.Services.AddScoped<Workspace>();
builder.Services.AddScoped<Toaster>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(o => o.DetailedErrors = builder.Environment.IsDevelopment());
builder.Services.AddHealthChecks();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseHttpsRedirection();
// wwwroot (css, js, logo, PWA manifest) - served before the fallback policy.
// Cache-Control: no-cache = the browser re-checks each file (304 if unchanged), so a new build's css / js is picked up
// at once instead of the stale copy browsers otherwise keep by their own heuristics (no header = cached for hours).
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
});
app.UseAuthentication();
if (authMode.Equals("Dev", StringComparison.OrdinalIgnoreCase))     // Dev sign-in: one SIGN_IN row per person per 8 hours
    app.Use(async (http, next) => { await http.RequestServices.GetRequiredService<SignInLog>().DevOnceAsync(http); await next(http); });
app.UseAuthorization();
app.UseAntiforgery();

app.MapHealthChecks("/healthz").AllowAnonymous();
app.MapEccmEndpoints();
app.MapEccmGuides();
app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

app.Run();
