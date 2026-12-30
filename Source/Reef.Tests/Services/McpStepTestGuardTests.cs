using FluentAssertions;
using Reef.Core.Mcp;

namespace Reef.Tests.Services;

public class McpStepTestGuardTests
{
    [Theory]
    [InlineData("SELECT id, updated_at, REPLACE(name, 'a', 'b') FROM orders;", true)]
    [InlineData("with t as (select 1 as id) select * from t", true)]
    [InlineData("SELECT 1; DELETE FROM orders", false)]
    [InlineData("SELECT 1 DELETE FROM orders", false)]
    [InlineData("SELECT 1DELETE FROM orders", false)]
    [InlineData("SELECT 1.eDELETE FROM orders", false)]
    [InlineData("WITH t AS (DELETE FROM orders RETURNING id) SELECT * FROM t", false)]
    [InlineData("SELECT * INTO copy FROM orders", false)]
    [InlineData("SELECT 1 /*!50000 UPDATE*/ orders", false)]
    [InlineData("EXEC close_orders", false)]
    public void IsRead_Statement_AcceptsOnlyASingleSelect(string sql, bool read) => McpStepTestGuard.IsRead(sql).Should().Be(read);
}
