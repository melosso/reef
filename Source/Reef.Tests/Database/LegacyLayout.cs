namespace Reef.Tests.Database;

public enum LegacyLayout
{
    BeforeUlids,
    Tagged,
    // Approvals table created before v0.5.2 and extended by later starts
    UpgradedApprovals
}
