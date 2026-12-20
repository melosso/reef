namespace Reef.Core.Workflows.Exceptions;

public sealed class WorkflowConflictException()
    : Exception("This workflow changed. Copy any unsaved edits, then reload the workflow and try again.");
