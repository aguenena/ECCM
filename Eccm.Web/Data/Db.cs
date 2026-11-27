using Dapper;
using Microsoft.Data.SqlClient;

namespace Eccm.Web.Data;

/// <summary>AmSpecApps connection (schema eccm). Entra auth: Active Directory Default
/// (managed identity in Azure; Visual Studio / az login locally).</summary>
public sealed class Db
{
    private readonly string _cs;

    static Db()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;   // expires_on -> ExpiresOn, approved_YN -> ApprovedYN
    }

    public Db(IConfiguration config)
    {
        _cs = config.GetConnectionString("Eccm")
              ?? throw new InvalidOperationException("ConnectionStrings:Eccm is missing (AmSpecApps).");
    }

    public SqlConnection Open()
    {
        var cn = new SqlConnection(_cs);
        cn.Open();
        return cn;
    }

    public async Task<SqlConnection> OpenAsync()
    {
        var cn = new SqlConnection(_cs);
        await cn.OpenAsync();
        return cn;
    }
}
