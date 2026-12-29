using FluentAssertions;
using Microsoft.Data.Sqlite;
using Npgsql;
using Reef.Core.Database;

namespace Reef.Tests.Services;

public class DatabaseErrorsTests
{
    [Theory]
    [InlineData("08006", true)] // connection lost
    [InlineData("40P01", true)] // deadlock
    [InlineData("53200", true)] // out of memory
    [InlineData("55P03", true)] // lock timeout
    [InlineData("57014", true)] // statement timeout
    [InlineData("57P01", true)] // server stops
    [InlineData("23505", false)] // duplicate key
    [InlineData("28P01", false)] // wrong password
    [InlineData("42601", false)] // syntax error
    [InlineData("42P01", false)] // missing table
    public void IsTransient_PostgresState_FollowsState(string state, bool transient) =>
        DatabaseErrors.IsTransient(new PostgresException("x", "ERROR", "ERROR", state)).Should().Be(transient);

    [Theory]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(1, false)]
    [InlineData(19, false)]
    public void IsTransient_SqliteCode_OnlyLocks(int code, bool transient) =>
        DatabaseErrors.IsTransient(new SqliteException("x", code)).Should().Be(transient);

    [Fact]
    public void IsTransient_OtherException_False() => DatabaseErrors.IsTransient(new InvalidOperationException()).Should().BeFalse();
}
