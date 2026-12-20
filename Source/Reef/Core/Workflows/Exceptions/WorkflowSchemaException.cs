namespace Reef.Core.Workflows.Exceptions;

public sealed class WorkflowSchemaException()
    : Exception("The stored workflow format is unsupported or incomplete. Check the database and Reef version.");
