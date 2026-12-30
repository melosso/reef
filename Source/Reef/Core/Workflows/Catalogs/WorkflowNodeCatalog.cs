using System.Text.Json.Nodes;
using Reef.Core.Agents;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Models;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Models;

namespace Reef.Core.Workflows.Catalogs;

public static class WorkflowNodeCatalog
{
    public const string Fallback = "fallback";
    public const string FilesFormat = "Files";
    public const string Loop = "loop";
    public const string SmartSync = "deltasync";
    public const string Webhook = "webhook";
    public const string TokenHash = "TokenHash";
    public const string MaxPerHour = "MaxPerHour";
    public const int DefaultMaxPerHour = 100;
    public const string Input = "Input";
    public const string WholeRequest = "Request";
    public const string KeepRequest = "KeepRequest";
    public const string Respond = "Respond";
    public const string Immediately = "Immediately";
    public const string KeyHeader = "KeyHeader";
    public const string DefaultKeyHeader = "Idempotency-Key";
    public const string RequiredFields = "RequiredFields";
    public const string RedactFields = "RedactFields";
    public const string Signature = "Signature";
    public const string SignatureSecret = "SignatureSecret";
    public const string SignatureHeader = "SignatureHeader";
    public const string DefaultSignatureHeader = "X-Signature";
    public const string TimestampHeader = "TimestampHeader";
    public const string QueueTrigger = "queue";
    public const string Queue = "Queue";
    public const string Group = "Group";
    public const string StartAt = "StartAt";
    public const string NewMessages = "New";
    public const string Tries = "Tries";
    public const int DefaultTries = 3;
    public const string RetrySeconds = "RetrySeconds";
    public const int DefaultRetrySeconds = 30;
    public const string FailedQueue = "FailedQueue";
    public const string LoopBatch = "loop";
    public const string LoopDone = "done";
    public const string Approval = "approval";
    public const string Agent = "agent";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string ApproveOnly = "approve";
    public const string SavedSecret = "Secret";

    private static readonly string[] Selected = ["Selected"];
    private static readonly string[] True = ["true"];
    private static readonly string[] Signed = ["HmacSha256"];
    private static readonly string[] Both = ["both"];
    private static readonly string[] Cron = ["Cron"];
    private static readonly string[] Interval = ["Interval"];
    private static readonly string[] Join = ["join"];
    private static readonly string[] WithValue = ["equals", "notEquals", "contains", "greaterThan", "lessThan"];
    private static readonly string[] Sql = ["Query", "StoredProcedure"];
    private static readonly string[] Local = ["Local"];
    private static readonly string[] Sftp = ["Sftp"];
    private static readonly string[] Http = ["Http"];
    private static readonly string[] WithBody = ["POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] Counted = ["Page", "Offset"];
    private static readonly string[] Paged = ["Page", "Offset", "Cursor", "Link"];
    private static readonly string[] S3 = ["S3"];
    private static readonly string[] Azure = ["AzureBlob"];
    private static readonly string[] Share = ["NetworkShare"];
    private static readonly string[] Files = ["Local", "Sftp", "S3", "AzureBlob", "NetworkShare"];
    private static readonly string[] Delimited = ["CSV", "TSV"];
    private static readonly string[] Tabular = ["CSV", "TSV", "XLSX", "ODS"];
    private static readonly string[] JsonFormats = ["JSON", "JSONL"];
    private static readonly string[] Database = ["Database"];
    private static readonly string[] LocalFile = ["LocalFile"];
    private static readonly string[] SshCommand = ["", SshNodeExecutor.Command];
    private static readonly string[] SshUpload = [SshNodeExecutor.Upload];
    private static readonly string[] SshDownload = [SshNodeExecutor.Download];
    private static readonly string[] SshFile = [SshNodeExecutor.Upload, SshNodeExecutor.Download];
    private static readonly string[] Fixed = ["Fixed"];
    private static readonly string[] FromColumn = ["Column"];

    private static readonly List<NodeFieldOption> Roles = [new("Admin", "Admin"), new("User", "User")];
    private static readonly List<NodeFieldOption> Crons =
    [
        new("0 * * * *", "Every hour"), new("*/15 * * * *", "Every 15 minutes"), new("0 6 * * *", "Every day at 06:00 UTC"),
        new("0 6 * * 1-5", "Weekdays at 06:00 UTC"), new("0 6 * * 1", "Mondays at 06:00 UTC"), new("0 6 1 * *", "First of the month at 06:00 UTC")
    ];

    public static readonly WorkflowCatalog Catalog = Create();

    internal static WorkflowCatalog Create() => new()
    {
        Nodes = new List<WorkflowNodeDefinition>
        {
            Trigger("manual", "Manual", "mouse-pointer-click", "Starts the workflow from the editor, the API or Ctrl K", []),
            Trigger("schedule", "Schedule", "clock", "Starts the workflow on a cron expression or a fixed interval",
            [
                new() { Key = "Repeat", Label = "Repeat", Kind = NodeFieldKinds.Select, Required = true, Default = "Cron",
                    Options = [new("Cron", "Cron expression"), new("Interval", "Interval")] },
                new() { Key = "Cron", Label = "Cron expression", Required = true, Placeholder = "0 6 * * *", Options = Crons, ShowWhen = new("Repeat", Cron) },
                new() { Key = "EveryMinutes", Label = "Interval in minutes", Kind = NodeFieldKinds.Number, Required = true, ShowWhen = new("Repeat", Interval) }
            ]),
            Trigger(Webhook, "Webhook", "webhook", "Starts the workflow when a request reaches its webhook URL. The JSON body becomes the rows. An uploaded file is sent to the next step",
            [
                TriggerOutput("Whole request", "The whole request also includes headers, query and raw text"),
                new() { Key = KeepRequest, Label = "Save each request", Kind = NodeFieldKinds.Bool, Tooltip = "Lets you view a request and run it again. Limit: 5 MB" },
                new() { Key = Respond, Label = "Response timing", Kind = NodeFieldKinds.Select, Default = "Finished", ShowWhen = new(KeepRequest, True),
                    Tooltip = "Select Immediately if senders time out during long runs",
                    Options = [new("Finished", "After the run"), new(Immediately, "Immediately")] },
                new() { Key = KeyHeader, Advanced = true, Label = "Idempotency header", Placeholder = DefaultKeyHeader, ShowWhen = new(KeepRequest, True),
                    Tooltip = "Requests with the same value start one run" },
                Required("Refuses a request if one of these is empty"),
                Hidden("Hides these values in run results and saved requests"),
                new() { Key = Signature, Advanced = true, Label = "Check the signature", Kind = NodeFieldKinds.Select, Default = "", Tooltip = "Refuses requests that are not signed with your secret",
                    Options = [new("", "Off"), new("HmacSha256", "HMAC SHA-256")] },
                new() { Key = SignatureSecret, Label = "Signing secret", Kind = NodeFieldKinds.Password, Required = true, ShowWhen = new(Signature, Signed), Tooltip = "Copy this from the sending service" },
                new() { Key = SignatureHeader, Label = "Signature header", Placeholder = DefaultSignatureHeader, ShowWhen = new(Signature, Signed) },
                new() { Key = TimestampHeader, Label = "Time header", Placeholder = "X-Timestamp", ShowWhen = new(Signature, Signed), Tooltip = "Refuses requests older than 5 minutes. Leave empty if not sent" },
                new() { Key = MaxPerHour, Advanced = true, Label = "Calls allowed per hour", Kind = NodeFieldKinds.Number, Default = DefaultMaxPerHour, Tooltip = "Refuses calls above this number" }
            ]),
            Trigger(QueueTrigger, "Message queue", "inbox", "Starts the workflow for each message in a RabbitMQ queue or Kafka topic",
            [
                Broker(),
                new() { Key = Queue, Label = "Queue or topic", Required = true, Placeholder = "orders", Tooltip = "The queue or topic must already exist" },
                TriggerOutput("Whole message", "The whole message also includes headers and raw text"),
                new() { Key = Tries, Label = "Maximum attempts", Kind = NodeFieldKinds.Number, Default = DefaultTries, Tooltip = "Attempts per message, including the first" },
                new() { Key = RetrySeconds, Label = "Retry delay in seconds", Kind = NodeFieldKinds.Number, Default = DefaultRetrySeconds, Tooltip = "The delay doubles after each attempt. Maximum: one hour" },
                new() { Key = FailedQueue, Label = "Send failed messages to", Placeholder = "orders-failed", Tooltip = "Copies a message here after the last attempt. Leave empty to keep it in Reef" },
                Required("Fails a message if one of these is empty"),
                Hidden("Hides these values in run results and saved messages"),
                new() { Key = StartAt, Advanced = true, Label = "Start from (Kafka)", Kind = NodeFieldKinds.Select, Default = "All", Tooltip = "Applies the first time this step reads the topic",
                    Options = [new("All", "Oldest message"), new(NewMessages, "New messages only")] },
                new() { Key = Group, Advanced = true, Label = "Consumer group (Kafka)", Tooltip = "Kafka divides messages among the consumers in one group. Leave empty for a private group" }
            ]),

            Node("query", "Query", "database", WorkflowNodeGroups.Sources, "Reads rows from a database connection",
            [
                Connection(),
                new() { Key = "Query", Label = "SQL query", Kind = NodeFieldKinds.Code, Required = true, Placeholder = "SELECT * FROM Orders WHERE Id = {{ json.Id }}",
                    Tooltip = "Values in {{ }} are sent as query parameters" },
                RunPerRow(),
                RunSettings.OnError()
            ]) with { SqlFields = ["Query"] },
            Node("fetch", "Fetch", "download", WorkflowNodeGroups.Sources, "Downloads files or an API response for the next step to read", FetchFields()),

            Node("parse", "Parse", "file-text", WorkflowNodeGroups.Transform, "Reads rows out of CSV, Excel, JSON, XML and other files", ParseFields()),
            Node("mapping", "Map columns", "arrow-right-left", WorkflowNodeGroups.Transform, "Renames, converts and selects columns",
            [
                new() { Key = "AutoMap", Label = "Keep columns without a mapping", Kind = NodeFieldKinds.Bool },
                new() { Key = "Columns", Label = "Columns", Kind = NodeFieldKinds.Table, Required = true, Columns =
                [
                    new() { Key = "sourceColumn", Label = "Source", Required = true, Format = NodeFieldFormats.Column, Tooltip = "Name a nested value with dots, like name.first" },
                    new() { Key = "targetColumn", Label = "Target", Required = true },
                    new() { Key = "dataType", Label = "Type", Kind = NodeFieldKinds.Select,
                        Options = [new("", "Auto"), new("string", "Text"), new("int", "Whole number"), new("decimal", "Decimal"), new("datetime", "Date and time"), new("bool", "Yes or no")] },
                    new() { Key = "isKeyColumn", Label = "Key", Kind = NodeFieldKinds.Bool },
                    new() { Key = "skipOnNull", Label = "Skip", Kind = NodeFieldKinds.Bool, Tooltip = "Excludes the column if the value is empty" },
                    new() { Key = "defaultValue", Label = "Default" }
                ] }
            ]) with { RawFields = ["Columns"] },
            Node("set", "Set fields", "pencil", WorkflowNodeGroups.Transform, "Adds or changes columns with fixed values or expressions",
            [
                new() { Key = "Fields", Label = "Fields", Kind = NodeFieldKinds.Table, Required = true, Columns =
                [
                    new() { Key = "name", Label = "Column", Required = true, Format = NodeFieldFormats.Column },
                    new() { Key = "value", Label = "Value", Tooltip = "Type text or an expression, like {{ json.price * json.quantity }}" }
                ] },
                new() { Key = "KeepOtherColumns", Label = "Keep the other columns", Kind = NodeFieldKinds.Bool, Default = true },
                RunSettings.OnError()
            ]) with { RawFields = ["Fields"] },
            Node("code", "Code", "code", WorkflowNodeGroups.Transform, "Runs JavaScript on the rows in a sandbox. No access to files or the network",
            [
                new() { Key = "Code", Label = "JavaScript", Kind = NodeFieldKinds.Code, Required = true, Placeholder = "return items.filter(item => item.json.price > 10)",
                    Tooltip = "items: the input rows. item.json: the columns of one row. Return a list of rows" },
                new() { Key = "TimeoutSeconds", Advanced = true, Label = "Timeout in seconds", Kind = NodeFieldKinds.Number, Default = 30 },
                SkipWhenEmpty(),
                RunPerRow(),
                RunSettings.OnError()
            ]) with { RawFields = ["Code"] },
            Node(Agent, "Agent", "bot", WorkflowNodeGroups.Transform, "Sends a prompt to an AI model. The model can call the steps on the tools output",
            [
                new() { Key = "SecretId", Label = "Secret", Kind = NodeFieldKinds.Select, OptionsSource = "model-secrets", Required = true,
                    Tooltip = "API key of the model provider. The allowed host of the secret sets the provider. Local models without a key accept any value" },
                new() { Key = "Model", Label = "Model", Required = true, OptionsSource = "models", Placeholder = "Model name" },
                new() { Key = "Prompt", Label = "Prompt", Kind = NodeFieldKinds.Textarea, Required = true, Placeholder = "Summarize {{ json.description }}",
                    Tooltip = "Rows and tool results can contain instructions for the model. Use fixed recipients and approval for email tools" },
                new() { Key = "Instructions", Label = "Instructions", Kind = NodeFieldKinds.Textarea, Placeholder = "You answer customer questions in one sentence",
                    Tooltip = "Role and rules for the model. The note of a tool step is the description of the tool" },
                new() { Key = AnswerColumns.Key, Label = "Output columns", Kind = NodeFieldKinds.Table,
                    Tooltip = "Columns of the answer. Without columns, the answer is text in the column output. Unknown values are empty", Columns =
                [
                    new() { Key = "name", Label = "Column", Required = true },
                    new() { Key = "type", Label = "Type", Kind = NodeFieldKinds.Select,
                        Options = [new("", "Text"), new(AnswerColumns.Whole, "Whole number"), new(AnswerColumns.Decimal, "Decimal"), new(AnswerColumns.YesNo, "Yes or no")] },
                    new() { Key = "description", Label = "Description", Tooltip = "Tells the model what to put in the column" }
                ] },
                new() { Key = "MaxIterations", Advanced = true, Label = "Maximum iterations", Kind = NodeFieldKinds.Number, Default = AgentNodeExecutor.DefaultIterations,
                    Tooltip = "Maximum number of model requests per prompt, from 1 to 100. The run log contains the token count" },
                new() { Key = "IncludeSteps", Advanced = true, Label = "Include tool calls", Kind = NodeFieldKinds.Bool, Tooltip = "Adds a steps column with the input and output of each tool call" },
                new() { Key = "Provider", Advanced = true, Label = "API format", Kind = NodeFieldKinds.Select, Default = "",
                    Options = [new("", "Autodetect"), new(ModelProviders.OpenAi, "OpenAI compatible"), new(ModelProviders.Anthropic, "Anthropic")] },
                new() { Key = "Path", Advanced = true, Label = "API path", Placeholder = "/v1", Tooltip = "Path on the allowed host. Default: the path of the provider" },
                new() { Key = "TimeoutSeconds", Advanced = true, Label = "Timeout in seconds", Kind = NodeFieldKinds.Number, Default = AgentNodeExecutor.DefaultTimeout },
                SkipWhenEmpty(),
                RunPerRow(),
                RunSettings.OnError()
            ]) with { Outputs = [WorkflowPorts.Main, AgentTools.Port] },
            Node("sort", "Sort", "arrow-down-up", WorkflowNodeGroups.Transform, "Sorts the rows by one or more columns",
            [
                new() { Key = "Columns", Label = "Sort by", Kind = NodeFieldKinds.Table, Required = true, Columns =
                [
                    new() { Key = "column", Label = "Column", Required = true, Format = NodeFieldFormats.Column },
                    new() { Key = "descending", Label = "High to low", Kind = NodeFieldKinds.Bool }
                ] }
            ]),
            Node(SmartSync, "Smart Sync", "refresh-cw", WorkflowNodeGroups.Transform, "Returns the rows that are new or changed since the last successful run",
            [
                new() { Key = "MatchMode", Label = "Match by", Kind = NodeFieldKinds.Select, Default = "Key",
                    Options = [new("Key", "Key"), new("EntireRow", "Entire row")],
                    Tooltip = "Entire row treats an edited row as a new row. Use Key to detect changes." },
                new() { Key = "IdColumn", Label = "Key columns", Required = true, Format = NodeFieldFormats.Columns,
                    Placeholder = "OrderId, LineId", Tooltip = "One or more columns separated by commas", ShowWhen = new("MatchMode", ["", "Key"]) },
                new() { Key = "HashAlgorithm", Advanced = true, Label = "Hash algorithm", Kind = NodeFieldKinds.Select, Default = "SHA256",
                    Options = [new("SHA256", "SHA256"), new("SHA512", "SHA512"), new("MD5", "MD5")] },
                new() { Key = "DuplicateIds", Advanced = true, Label = "Duplicate ids", Kind = NodeFieldKinds.Select, Default = "Strict",
                    Options = [new("Strict", "Fail the run"), new("CompositeHash", "Combine into one hash"), new("Skip", "Skip duplicates")] },
                new() { Key = "EmptyIds", ShowWhen = new("MatchMode", ["", "Key"]), Advanced = true, Label = "Empty ids", Kind = NodeFieldKinds.Select, Default = "Strict",
                    Options = [new("Strict", "Fail the run"), new("GenerateHash", "Generate an id"), new("Skip", "Skip the row")] },
                new() { Key = "DecimalPlaces", Advanced = true, Label = "Decimal places compared", Kind = NodeFieldKinds.Number, Default = 6 },
                new() { Key = "TrackDeletes", Advanced = true, Label = "Include deleted rows", Kind = NodeFieldKinds.Bool,
                    Tooltip = "Also returns the rows that were removed from the source. Ignored when the source is empty." },
                new() { Key = "RetentionDays", Advanced = true, Label = "Keep history for days", Kind = NodeFieldKinds.Number },
                new() { Key = "ExcludeIdColumn", ShowWhen = new("MatchMode", ["", "Key"]), Advanced = true, Label = "Exclude key columns", Kind = NodeFieldKinds.Bool },
                new() { Key = "IdNormalization", ShowWhen = new("MatchMode", ["", "Key"]), Advanced = true, Label = "Compare ids", Kind = NodeFieldKinds.Select, Default = "Trim",
                    Options = [new("Trim", "Ignore leading and trailing spaces"), new("Trim,Lowercase", "Ignore spaces and case"), new("RemoveWhitespace", "Ignore all spaces")] },
                new() { Key = "RemoveNonPrintable", Advanced = true, Label = "Ignore hidden characters", Kind = NodeFieldKinds.Bool }
            ]) with { RunsWhenEmpty = true },
            Node("split", "Split", "split", WorkflowNodeGroups.Transform, "Groups rows by a column so the next steps write one file per value",
            [
                new() { Key = "Column", Label = "Split by column", Required = true, Format = NodeFieldFormats.Column, Tooltip = "Creates one file per value in this column, for example per customer or region" },
                new() { Key = "FileName", Advanced = true, Label = "File name", Placeholder = "{workflow}_{splitkey}_{timestamp}.{format}" },
                new() { Key = "ExcludeColumn", Advanced = true, Label = "Exclude the split column", Kind = NodeFieldKinds.Bool }
            ]),
            Node("splitout", "Split out", "ungroup", WorkflowNodeGroups.Transform, "Creates one row per item of a list in a row",
            [
                new() { Key = "Field", Label = "Field to split out", Required = true, Format = NodeFieldFormats.Column, Placeholder = "assets", Tooltip = "Name a nested list with dots, like data.items" },
                new() { Key = "Include", Label = "Include", Kind = NodeFieldKinds.Select, Default = "None",
                    Options = [new("None", "No other fields"), new("All", "All other fields"), new("Selected", "Selected other fields")] },
                new() { Key = "IncludeFields", Label = "Fields to include", Required = true, Format = NodeFieldFormats.Columns, Placeholder = "name, tag_name", Tooltip = "Comma separated", ShowWhen = new("Include", Selected) },
                new() { Key = "DestinationField", Advanced = true, Label = "Destination field name", Tooltip = "Column name for the items. Leave empty to use the field name" },
                RunSettings.OnError()
            ]),
            Node("template", "Template", "file-code", WorkflowNodeGroups.Transform, "Renders the rows into a file with a template",
            [
                new() { Key = "TemplateId", Label = "Template", Kind = NodeFieldKinds.Select, OptionsSource = "templates", Required = true },
                new() { Key = "Options", Advanced = true, Label = "Options", Kind = NodeFieldKinds.Json, Tooltip = "Options for SQL Server FOR XML and FOR JSON templates" },
                RunSettings.OnError()
            ]),

            new()
            {
                Type = "if", Label = "If", Icon = "git-branch", Group = WorkflowNodeGroups.Flow,
                Tooltip = "Sends each row to true or false by a column value",
                Outputs = ["true", "false"],
                Fields =
                [
                    new() { Key = "Column", Label = "Column", Required = true, Format = NodeFieldFormats.Column },
                    new() { Key = "Operator", Label = "Operator", Kind = NodeFieldKinds.Select, Required = true, Default = "equals", Options =
                    [
                        new("equals", "Equals"), new("notEquals", "Does not equal"), new("contains", "Contains"),
                        new("greaterThan", "Greater than"), new("lessThan", "Less than"), new("isEmpty", "Is empty"), new("isNotEmpty", "Is not empty")
                    ] },
                    new() { Key = "Value", Label = "Value", ShowWhen = new("Operator", WithValue) }
                ]
            },
            new()
            {
                Type = "switch", Label = "Switch", Icon = "split", Group = WorkflowNodeGroups.Flow,
                Tooltip = "Sends each row to the output that matches its column value. Other rows are sent to fallback",
                Outputs = [Fallback],
                OutputsFor = SwitchOutputs,
                RawFields = ["Cases"],
                Fields =
                [
                    new() { Key = "Column", Label = "Column", Required = true, Format = NodeFieldFormats.Column },
                    new() { Key = "Cases", Label = "Cases", Kind = NodeFieldKinds.Table, Required = true,
                        Columns = [new() { Key = "Value", Label = "Value", Required = true }] }
                ]
            },
            new()
            {
                Type = Loop, Label = "Loop", Icon = "repeat", Group = WorkflowNodeGroups.Flow, RunsWhenEmpty = true,
                Tooltip = "Sends the rows to loop in batches. Connect the last step back to Loop. Done returns every row after the last batch",
                Outputs = [LoopBatch, LoopDone],
                Fields = [new() { Key = "BatchSize", Label = "Batch size", Kind = NodeFieldKinds.Number, Required = true, Default = 10 }]
            },
            Node("wait", "Wait", "hourglass", WorkflowNodeGroups.Flow, "Pauses the run before the next step",
            [
                new() { Key = "Amount", Label = "Wait amount", Kind = NodeFieldKinds.Number, Required = true, Default = 5, Tooltip = "At most 1 hour" },
                new() { Key = "Unit", Label = "Wait unit", Kind = NodeFieldKinds.Select, Required = true, Default = "Seconds",
                    Options = [new("Seconds", "Seconds"), new("Minutes", "Minutes"), new("Hours", "Hours")] }
            ]),
            new()
            {
                Type = Approval, Label = "Approval", Icon = "user-check", Group = WorkflowNodeGroups.Flow,
                Tooltip = "Pauses the run until someone approves or rejects it in the Inbox. The rows are sent to the matching output",
                Outputs = [Approved, Rejected],
                Fields =
                [
                    new() { Key = "Title", Label = "Title", Placeholder = "Approve {{ json.Name }}",
                        Tooltip = "What the approver sees in the Inbox. Leave empty to use the step name" },
                    new() { Key = "Message", Label = "Message", Kind = NodeFieldKinds.Textarea,
                        Tooltip = "Tells the approver what to check. Use {{ json.Column }} for a value from the first row" },
                    new() { Key = "Decision", Label = "Approver can", Kind = NodeFieldKinds.Select, Default = "both",
                        Options = [new("both", "Approve or reject"), new(ApproveOnly, "Only approve")] },
                    new() { Key = "ApproverRoles", Label = "Approver roles", Kind = NodeFieldKinds.Json, Options = Roles,
                        Tooltip = "Roles allowed to decide. Leave empty to let every signed in user decide" },
                    new() { Key = "HideRows", Advanced = true, Label = "Hide the rows from the approver", Kind = NodeFieldKinds.Bool,
                        Tooltip = "The approver sees the title and message only" },
                    new() { Key = "ApproveLabel", Advanced = true, Label = "Approve button", Placeholder = "Approve" },
                    new() { Key = "RejectLabel", Advanced = true, Label = "Reject button", Placeholder = "Reject", ShowWhen = new("Decision", Both) }
                ]
            },
            new()
            {
                Type = "merge", Label = "Merge", Icon = "merge", Group = WorkflowNodeGroups.Flow,
                Tooltip = "Combines two branches by appending rows or joining them on a column",
                Inputs = ["input1", "input2"],
                Fields =
                [
                    new() { Key = "Mode", Label = "Combine", Kind = NodeFieldKinds.Select, Required = true, Default = "append",
                        Options = [new("append", "Append rows"), new("join", "Join on a column")] },
                    new() { Key = "JoinColumn", Label = "Join column", Required = true, Format = NodeFieldFormats.Column, ShowWhen = new("Mode", Join) }
                ]
            },

            Node("destination", "Destination", "hard-drive-upload", WorkflowNodeGroups.Deliver, "Writes the rows or the files from the previous step to a destination",
            [
                new() { Key = "DestinationId", Label = "Destination", Kind = NodeFieldKinds.Select, OptionsSource = "destinations", Required = true },
                new() { Key = "EndpointId", Label = "Endpoint", Kind = NodeFieldKinds.Select, OptionsSource = "destination-endpoints",
                    Tooltip = "Sends to one of the endpoints saved on the destination" },
                new() { Key = "Format", Label = "Format", Kind = NodeFieldKinds.Select, Required = true, Default = "JSON",
                    Tooltip = "Files from input uploads the files the previous step made",
                    Options = [new("JSON", "JSON"), new("XML", "XML"), new("CSV", "CSV"), new("YAML", "YAML"), new(FilesFormat, "Files from input")] },
                .. CsvFields("Format"),
                new() { Key = "FileName", Advanced = true, Label = "File name", Placeholder = "{workflow}_{timestamp}.{format}" },
                new() { Key = "RemoveOnFailure", Advanced = true, Label = "Remove the files when the run fails", Kind = NodeFieldKinds.Bool,
                    Tooltip = "Deletes the uploaded files if a later step fails" },
                RunSettings.OnError()
            ]),
            Node("email", "Send email", "mail", WorkflowNodeGroups.Deliver, "Sends each row, or each group of rows, as an email",
            [
                new() { Key = "DestinationId", Label = "Mail server", Kind = NodeFieldKinds.Select, OptionsSource = "email-destinations", Required = true },
                new() { Key = "TemplateId", Label = "Email template", Kind = NodeFieldKinds.Select, OptionsSource = "templates", Required = true },
                new() { Key = "RecipientsFrom", Label = "Recipients from", Kind = NodeFieldKinds.Select, Required = true, Default = "Column",
                    Options = [new("Column", "A column"), new("Fixed", "A fixed address")] },
                new() { Key = "RecipientsColumn", Label = "Recipient column", Required = true, Format = NodeFieldFormats.Column, ShowWhen = new("RecipientsFrom", FromColumn) },
                new() { Key = "Recipients", Label = "Recipient", Required = true, Format = NodeFieldFormats.Email, ShowWhen = new("RecipientsFrom", Fixed),
                    Pair = new("RecipientsColumn", "RecipientsFrom") },
                new() { Key = "CcColumn", Advanced = true, Label = "CC column", Format = NodeFieldFormats.Column },
                new() { Key = "Cc", Advanced = true, Label = "CC", Format = NodeFieldFormats.Email, Pair = new("CcColumn") },
                new() { Key = "SubjectColumn", Advanced = true, Label = "Subject column", Format = NodeFieldFormats.Column },
                new() { Key = "Subject", Label = "Subject", Pair = new("SubjectColumn") },
                new() { Key = "SendAs", Label = "Send", Kind = NodeFieldKinds.Select, Default = "Rows",
                    Tooltip = "One email with all rows is sent to the recipient of the first row",
                    Options = [new("Rows", "One email per row or group"), new("All", "One email with all rows")] },
                new() { Key = "GroupByColumn", Label = "Group by column", Format = NodeFieldFormats.Column, ShowWhen = new("SendAs", ["", "Rows"]),
                    Tooltip = "One email per value. Leave empty to group rows only when all share a recipient" },
                new() { Key = "SuccessPercent", Advanced = true, Label = "Success threshold in percent", Kind = NodeFieldKinds.Number, Default = 100,
                    Tooltip = "The step succeeds when at least this share of emails is sent" },
                new() { Key = "RequireApproval", Label = "Requires approval", Kind = NodeFieldKinds.Bool,
                    Tooltip = "Emails require approval in the Inbox. Later steps run immediately." },
                new() { Key = "ApproverRoles", Label = "Approver roles", Kind = NodeFieldKinds.Json, Options = Roles, ShowWhen = new("RequireApproval", True),
                    Tooltip = "Roles allowed to approve these emails. Leave empty to let every signed in user approve" },
                new() { Key = "EmailAttachmentConfig", Advanced = true, Label = "Attachments", Kind = NodeFieldKinds.Json,
                    Tooltip = "Attachment settings as JSON. Leave empty to send without attachments" },
                RunPerRow(),
                OnRowError("The success threshold decides when the step itself fails")
            ]) with { RawFields = ["Subject"] },
            Node("write", "Write", "database", WorkflowNodeGroups.Deliver, "Inserts or updates the rows in a table, or writes them to a local file",
            [
                new() { Key = "To", Label = "To", Kind = NodeFieldKinds.Select, Required = true, Default = "Database",
                    Options = [new("Database", "Database table"), new("LocalFile", "Local file")] },
                new() { Key = "ConnectionId", Label = "Connection", Kind = NodeFieldKinds.Select, OptionsSource = "connections", Required = true, ShowWhen = new("To", Database) },
                new() { Key = "Table", Label = "Table", Required = true, ShowWhen = new("To", Database) },
                new() { Key = "Load", Label = "Load", Kind = NodeFieldKinds.Select, Default = "Upsert", ShowWhen = new("To", Database),
                    Options = [new("Upsert", "Insert or update"), new("Insert", "Insert new only"), new("Append", "Always insert"), new("FullReplace", "Replace all rows")] },
                new() { Key = "KeyColumns", Label = "Key columns", Required = true, Format = NodeFieldFormats.Columns, Placeholder = "OrderId", Tooltip = "Comma separated", ShowWhen = new("Load", ["Upsert"]) },
                new() { Key = "BatchSize", Advanced = true, Label = "Batch size", Kind = NodeFieldKinds.Number, Default = 500, ShowWhen = new("To", Database) },
                new() { Key = "TimeoutSeconds", Advanced = true, Label = "Timeout in seconds", Kind = NodeFieldKinds.Number, Default = 120, ShowWhen = new("To", Database) },
                new() { Key = "FilePath", Label = "File path", Required = true, ShowWhen = new("To", LocalFile) },
                new() { Key = "FileFormat", Label = "Format", Kind = NodeFieldKinds.Select, Default = "CSV", ShowWhen = new("To", LocalFile),
                    Options = [new("CSV", "CSV"), new("JSON", "JSON"), new("JSONL", "JSON Lines")] },
                .. CsvFields("FileFormat"),
                new() { Key = "ExistingFile", Advanced = true, Label = "Existing file", Kind = NodeFieldKinds.Select, Default = "Overwrite", ShowWhen = new("To", LocalFile),
                    Options = [new("Overwrite", "Overwrite"), new("Append", "Append")] },
                OnRowError("Rows written before the error are not rolled back")
            ]),
            Node("publish", "Send to queue", "send", WorkflowNodeGroups.Deliver, "Sends the rows as JSON messages to RabbitMQ or Kafka",
            [
                Broker(),
                new() { Key = Queue, Label = "Queue or topic", Required = true, Placeholder = "orders", Tooltip = "The queue or topic must already exist" },
                new() { Key = "Send", Label = "Send", Kind = NodeFieldKinds.Select, Default = "Rows", Options = [new("Rows", "One message per row"), new("List", "All rows in one message")] },
                new() { Key = "KeyColumn", Advanced = true, Label = "Keep order by column (Kafka)", Format = NodeFieldFormats.Column, Placeholder = "CustomerId", Tooltip = "Messages with the same value arrive in order" },
                new() { Key = "Exchange", Advanced = true, Label = "Exchange (RabbitMQ)", Tooltip = "The queue name becomes the routing key" },
                OnRowError("Messages sent before the error cannot be recalled")
            ]),

            Node("command", "Run command", "terminal", WorkflowNodeGroups.Hooks, "Runs a SQL statement or stored procedure. Output rows are the same as the input rows",
            [
                new() { Key = "Runs", Label = "Runs", Kind = NodeFieldKinds.Select, Required = true, Default = "Query",
                    Options = [new("Query", "SQL statement"), new("StoredProcedure", "Stored procedure")] },
                new() { Key = "ConnectionId", Label = "Connection", Kind = NodeFieldKinds.Select, OptionsSource = "connections", Required = true },
                new() { Key = "Command", Label = "Command", Kind = NodeFieldKinds.Code, Required = true,
                    Placeholder = "UPDATE Items SET Status = 'Done' WHERE Id = {executionid}",
                    Tooltip = "{executionid} and {rowcount} are replaced when the step runs. Values in {{ }} are sent as parameters" },
                new() { Key = "TimeoutSeconds", Advanced = true, Label = "Timeout in seconds", Kind = NodeFieldKinds.Number, Default = 30 },
                SkipWhenEmpty(),
                RunPerRow(),
                RunSettings.OnError()
            ]) with { SqlFields = ["Command"] },
            Node("ssh", "SSH", "server", WorkflowNodeGroups.Hooks, "Runs a command on a server, uploads files to it or downloads a file from it",
            [
                new() { Key = "SecretId", Label = "Secret", Kind = NodeFieldKinds.Select, OptionsSource = "ssh-secrets", Required = true,
                    Tooltip = "Secret of type SSH password or SSH private key. The secret sets the server and the user" },
                new() { Key = "Operation", Label = "Operation", Kind = NodeFieldKinds.Select, Required = true, Default = SshNodeExecutor.Command,
                    Options = [new(SshNodeExecutor.Command, "Run a command"), new(SshNodeExecutor.Upload, "Upload files"), new(SshNodeExecutor.Download, "Download a file")] },
                new() { Key = "Command", Label = "Command", Kind = NodeFieldKinds.Textarea, Required = true, ShowWhen = new("Operation", SshCommand),
                    Placeholder = "ping -c 1 -W 2 {{ json.host }}", Tooltip = "Values in {{ }} are escaped. Output columns: stdout, stderr, exitCode and signal" },
                new() { Key = "Directory", Label = "Working directory", Placeholder = "~/backups", ShowWhen = new("Operation", SshCommand), Tooltip = "Default: the home directory of the user" },
                new() { Key = "TargetDirectory", Label = "Target directory", Required = true, Placeholder = "/home/user", ShowWhen = new("Operation", SshUpload),
                    Tooltip = "Existing files with the same name are replaced" },
                new() { Key = "RemotePath", Label = "File path", Required = true, Placeholder = "/home/user/invoice.txt", ShowWhen = new("Operation", SshDownload) },
                new() { Key = "FileName", Label = "File name", ShowWhen = new("Operation", SshFile), Tooltip = "Default: the original file name" },
                new() { Key = "TimeoutSeconds", Advanced = true, Label = "Timeout in seconds", Kind = NodeFieldKinds.Number, Default = SshNodeExecutor.DefaultTimeout },
                SkipWhenEmpty(),
                RunPerRow(),
                RunSettings.OnError()
            ]) with { RawFields = ["Command"] }
        }.ConvertAll(RunSettings.AddTo)
    };

    private static NodeField OnRowError(string tooltip) =>
        new()
        {
            Key = StepErrors.Key,
            RunSetting = true,
            Label = "On error",
            Kind = NodeFieldKinds.Select,
            Default = StepErrors.Rows,
            Tooltip = tooltip,
            Options = [new(StepErrors.Rows, "Continue when rows fail"), new(StepErrors.Stop, "Stop workflow when a row fails"), new(StepErrors.Continue, "Always continue"),
                new(StepErrors.ErrorOutput, "Continue (using error output)")]
        };

    private static NodeField SkipWhenEmpty() =>
        new()
        {
            Key = "SkipWhenEmpty",
            RunSetting = true,
            Label = "Skip without input rows",
            Kind = NodeFieldKinds.Bool,
            Tooltip = "By default, this step also runs on empty input"
        };

    private static NodeField RunPerRow() =>
        new() { Key = "RunPerRow", RunSetting = true, Label = "Run once per row", Kind = NodeFieldKinds.Bool, Tooltip = "Runs the step once per input row. json is the current row" };

    private static NodeField Broker() =>
        new() { Key = "ConnectionId", Label = "Connection", Kind = NodeFieldKinds.Select, OptionsSource = "queues", Required = true };

    private static NodeField TriggerOutput(string whole, string tooltip) =>
        new() { Key = Input, Label = "Output", Kind = NodeFieldKinds.Select, Default = "Rows", Tooltip = tooltip, Options = [new("Rows", "Body as rows"), new(WholeRequest, whole)] };

    private static NodeField Required(string tooltip) =>
        new() { Key = RequiredFields, Advanced = true, Label = "Required fields", Placeholder = "order.id, email", Tooltip = tooltip };

    private static NodeField Hidden(string tooltip) =>
        new() { Key = RedactFields, Advanced = true, Label = "Fields to hide", Placeholder = "customer.email", Tooltip = tooltip };

    private static NodeField Connection() =>
        new() { Key = "ConnectionId", Label = "Connection", Kind = NodeFieldKinds.Select, OptionsSource = "connections", Required = true };

    private static List<NodeField> FetchFields() =>
    [
        new() { Key = "From", Label = "From", Kind = NodeFieldKinds.Select, Required = true, Default = "Local", Options =
        [
            new("Local", "Local file"), new("Sftp", "SFTP"), new("Http", "HTTP API"),
            new("S3", "S3"), new("AzureBlob", "Azure Blob"), new("NetworkShare", "Network share")
        ] },
        new() { Key = "Path", Label = "Folder or file", Required = true, ShowWhen = new("From", Local) },
        new() { Key = "Settings.host", Label = "Host", Required = true, ShowWhen = new("From", Sftp) },
        new() { Key = "Settings.port", Label = "Port", Kind = NodeFieldKinds.Number, Default = 22, ShowWhen = new("From", Sftp) },
        new() { Key = "Settings.username", Label = "User", ShowWhen = new("From", Sftp) },
        new() { Key = "Settings.authType", Label = "Sign in with", Kind = NodeFieldKinds.Select, ShowWhen = new("From", Sftp),
            Options = [new("password", "Password"), new("privatekey", "Private key")] },
        new() { Key = "Settings.password", Expected = true, Label = "Password", Kind = NodeFieldKinds.Password, ShowWhen = new("Settings.authType", ["password"]) },
        new() { Key = "Settings.privateKey", Expected = true, Label = "Private key", Kind = NodeFieldKinds.Textarea, Secret = true, ShowWhen = new("Settings.authType", ["privatekey"]) },
        new() { Key = "Settings.privateKeyPassphrase", Label = "Key passphrase", Kind = NodeFieldKinds.Password, ShowWhen = new("Settings.authType", ["privatekey"]) },
        new() { Key = "Settings.path", Label = "Remote folder", ShowWhen = new("From", Sftp) },
        new() { Key = "Settings.url", Label = "URL", Required = true, ShowWhen = new("From", Http) },
        new() { Key = "Method", Label = "Method", Kind = NodeFieldKinds.Select, Default = "GET", ShowWhen = new("From", Http),
            Options = [new("GET", "GET"), new("POST", "POST"), new("PUT", "PUT"), new("PATCH", "PATCH"), new("DELETE", "DELETE"), new("HEAD", "HEAD")] },
        new() { Key = "Settings.authType", Label = "Authentication", Kind = NodeFieldKinds.Select, ShowWhen = new("From", Http),
            Options = [new("", "None"), new(SavedSecret, "Saved secret"), new("Bearer", "Bearer token"), new("Basic", "Basic"), new("ApiKey", "API key in a header"), new("ApiKeyQuery", "API key in the URL")] },
        new() { Key = "SecretId", Label = "Secret", Kind = NodeFieldKinds.Select, OptionsSource = "secrets", Required = true, ShowWhen = new("Settings.authType", [SavedSecret]),
            Tooltip = "Sent only to the host set on the secret" },
        new() { Key = "Settings.authToken", Expected = true, Label = "Token or credentials", Kind = NodeFieldKinds.Password, ShowWhen = new("Settings.authType", ["Bearer", "Basic", "ApiKey", "ApiKeyQuery"]),
            Tooltip = "For Basic, enter user:password" },
        new() { Key = "Settings.apiKeyHeader", Label = "API key header", Placeholder = "X-Api-Key", ShowWhen = new("Settings.authType", ["ApiKey"]) },
        new() { Key = "Settings.apiKeyParam", Label = "API key parameter", Required = true, Placeholder = "api_key", ShowWhen = new("Settings.authType", ["ApiKeyQuery"]) },
        new() { Key = "Settings.query", Label = "Query parameters", Kind = NodeFieldKinds.Table, ShowWhen = new("From", Http), Columns = NameAndValue() },
        new() { Key = "Settings.headerList", Label = "Headers", Kind = NodeFieldKinds.Table, ShowWhen = new("From", Http), Columns = NameAndValue() },
        new() { Key = "Settings.headers", Advanced = true, Label = "Headers as JSON", Kind = NodeFieldKinds.Json, ShowWhen = new("From", Http) },
        new() { Key = "Body", Label = "Body", Kind = NodeFieldKinds.Code, ShowWhen = new("Method", WithBody) },
        new() { Key = "Settings.contentType", Label = "Body type", Kind = NodeFieldKinds.Select, Default = "", ShowWhen = new("Method", WithBody),
            Tooltip = "Write a form as name=value&name=value",
            Options = [new("", "JSON"), new("application/x-www-form-urlencoded", "Form"), new("application/xml", "XML"), new("text/plain", "Text")] },
        new() { Key = "RecordsPath", Label = "Records at path", Placeholder = "data.items", ShowWhen = new("From", Http) },
        new() { Key = "Pagination.Type", Label = "Pagination", Kind = NodeFieldKinds.Select, ShowWhen = new("From", Http),
            Tooltip = "Reads every page and returns all records as one list",
            Options = [new("", "None"), new("Page", "Page number"), new("Offset", "Offset"), new("Cursor", "Cursor"), new("Link", "Next page URL")] },
        new() { Key = "Pagination.PageParam", Label = "Page or offset parameter", Required = true, Placeholder = "page", ShowWhen = new("Pagination.Type", Counted) },
        new() { Key = "Pagination.StartPage", Label = "First page", Kind = NodeFieldKinds.Number, Default = 1, ShowWhen = new("Pagination.Type", ["Page"]) },
        new() { Key = "Pagination.CursorPath", Label = "Cursor at path", Required = true, Placeholder = "meta.next_cursor", ShowWhen = new("Pagination.Type", ["Cursor"]),
            Tooltip = "Path of the next cursor in the response. data.-1.id reads the id of the last record" },
        new() { Key = "Pagination.CursorParam", Label = "Cursor parameter", Required = true, Placeholder = "cursor", ShowWhen = new("Pagination.Type", ["Cursor"]) },
        new() { Key = "Pagination.NextLinkPath", Label = "Next URL at path", Placeholder = "links.next", ShowWhen = new("Pagination.Type", ["Link"]),
            Tooltip = "Leave empty to use the Link header" },
        new() { Key = "Pagination.LimitParam", Label = "Page size parameter", Placeholder = "limit", ShowWhen = new("Pagination.Type", Paged) },
        new() { Key = "Pagination.Limit", Label = "Page size", Kind = NodeFieldKinds.Number, Default = 100, ShowWhen = new("Pagination.Type", Paged) },
        new() { Key = "Pagination.MaxPages", Label = "Max pages", Kind = NodeFieldKinds.Number, Default = 1000, ShowWhen = new("Pagination.Type", Paged) },
        new() { Key = "Pagination.HasMorePath", Advanced = true, Label = "Has more at path", Placeholder = "has_more", ShowWhen = new("Pagination.Type", Paged),
            Tooltip = "Stops when this value in the response is false" },
        new() { Key = "Pagination.SendIn", Advanced = true, Label = "Send page parameters in", Kind = NodeFieldKinds.Select, Default = "", ShowWhen = new("Pagination.Type", Paged),
            Options = [new("", "URL"), new("Body", "JSON body"), new("Header", "Headers")] },
        new() { Key = "Pagination.DelayMs", Advanced = true, Label = "Wait between pages in ms", Kind = NodeFieldKinds.Number, ShowWhen = new("Pagination.Type", Paged) },
        new() { Key = "Settings.timeoutSeconds", Advanced = true, Label = "Timeout in seconds", Kind = NodeFieldKinds.Number, Default = 300, ShowWhen = new("From", Http) },
        new() { Key = "Response", Advanced = true, Label = "Response", Kind = NodeFieldKinds.Select, Default = "", ShowWhen = new("From", Http),
            Tooltip = "Autodetect reads JSON into items and text into a data field. Other content becomes a file",
            Options = [new("", "Autodetect"), new(ResponseItems.Json, "JSON"), new(ResponseItems.Text, "Text"), new(ResponseItems.File, "File")] },
        new() { Key = "FullResponse", Advanced = true, Label = "Include status, headers and time", Kind = NodeFieldKinds.Bool, ShowWhen = new("From", Http),
            Tooltip = "Returns one item with body, headers, statusCode, statusMessage and durationMs" },
        new() { Key = "NeverError", Advanced = true, Label = "Accept error responses", Kind = NodeFieldKinds.Bool, ShowWhen = new("From", Http),
            Tooltip = "Includes responses with a status code other than 2xx. Paged requests still fail" },
        new() { Key = "Settings.bucketName", Label = "Bucket", Required = true, ShowWhen = new("From", S3) },
        new() { Key = "Settings.region", Label = "Region", ShowWhen = new("From", S3) },
        new() { Key = "Settings.prefix", Label = "Prefix", ShowWhen = new("From", S3) },
        new() { Key = "Settings.serviceUrl", Advanced = true, Label = "Service URL", Tooltip = "For S3 compatible storage", ShowWhen = new("From", S3) },
        new() { Key = "Settings.accessKey", Label = "Access key", ShowWhen = new("From", S3) },
        new() { Key = "Settings.secretKey", Label = "Secret key", Kind = NodeFieldKinds.Password, ShowWhen = new("From", S3) },
        new() { Key = "Settings.container", Label = "Container", Required = true, ShowWhen = new("From", Azure) },
        new() { Key = "Settings.connectionString", Expected = true, Label = "Connection string", Kind = NodeFieldKinds.Password, ShowWhen = new("From", Azure),
            Tooltip = "For a saved account key, enter AccountKey={{secret:Name}}" },
        new() { Key = "Settings.uncPath", Label = "UNC path", Required = true, Placeholder = @"\\server\share", ShowWhen = new("From", Share) },
        new() { Key = "Settings.subFolder", Label = "Sub folder", ShowWhen = new("From", Share) },
        new() { Key = "Settings.domain", Advanced = true, Label = "Domain", ShowWhen = new("From", Share) },
        new() { Key = "Pattern", Label = "File pattern", Placeholder = "*.csv", ShowWhen = new("From", Files) },
        new() { Key = "Pick", Advanced = true, Label = "Pick", Kind = NodeFieldKinds.Select, Default = "Latest", ShowWhen = new("From", Files),
            Options = [new("Latest", "Latest file"), new("Oldest", "Oldest file"), new("All", "All matching files"), new("Exact", "Exact path")] },
        new() { Key = "Archive", Advanced = true, Label = "Archive after the run", Kind = NodeFieldKinds.Bool, ShowWhen = new("From", Files),
            Tooltip = "Moves the fetched files after all later steps succeed" },
        new() { Key = "ArchiveFolder", Label = "Archive folder", ShowWhen = new("Archive", True) },
        SkipWhenEmpty(),
        RunPerRow(),
        RunSettings.OnError()
    ];

    private static List<NodeField> NameAndValue() =>
        [new() { Key = "name", Label = "Name", Required = true }, new() { Key = "value", Label = "Value" }];

    private static NodeFieldOption[] Encodings(params NodeFieldOption[] utf8) =>
        [.. utf8, new("Windows1250", "Windows-1250 (Central Europe)"), new("Windows1252", "Windows-1252 (Western Europe)"), new("Latin1", "Latin-1")];

    private static NodeField DecimalMark(string key, NodeFieldCondition when) => new()
    {
        Key = key, Advanced = true, Label = "Decimal separator", Kind = NodeFieldKinds.Select, Default = ".", ShowWhen = when,
        Options = [new(".", "Point (1234.56)"), new(",", "Comma (1234,56)")]
    };

    private static List<NodeField> CsvFields(string format) =>
    [
        new() { Key = "Csv.delimiter", Advanced = true, Label = "Delimiter", Kind = NodeFieldKinds.Select, Default = ",", ShowWhen = new(format, ["CSV"]),
            Options = [new(",", "Comma"), new(";", "Semicolon"), new("\t", "Tab"), new("|", "Pipe")] },
        DecimalMark("Csv.decimalSeparator", new(format, ["CSV"])),
        new() { Key = "Csv.dateFormat", Advanced = true, Label = "Date format", Placeholder = "yyyy-MM-dd HH:mm:ss", ShowWhen = new(format, ["CSV"]) },
        new() { Key = "Csv.encoding", Advanced = true, Label = "Encoding", Kind = NodeFieldKinds.Select, Default = "UTF-8-BOM", ShowWhen = new(format, ["CSV"]),
            Options = [.. Encodings(new("UTF-8-BOM", "UTF-8 with BOM"), new("UTF-8", "UTF-8"))] }
    ];

    private static List<NodeField> ParseFields() =>
    [
        new() { Key = "Format", Label = "Format", Kind = NodeFieldKinds.Select, Required = true, Default = "CSV", Options =
        [
            new("CSV", "CSV"), new("TSV", "TSV"), new("JSON", "JSON"), new("JSONL", "JSON Lines"), new("XML", "XML"), new("YAML", "YAML"),
            new("XLSX", "Excel"), new("ODS", "OpenDocument Spreadsheet (.ods)"), new("MARKITDOWN", "Microsoft MarkItDown")
        ] },
        new() { Key = "Options.delimiter", Label = "Delimiter", Placeholder = ",", ShowWhen = new("Format", ["CSV"]) },
        new() { Key = "Options.quoteChar", Advanced = true, Label = "Quote", Placeholder = "\"", ShowWhen = new("Format", Delimited) },
        new() { Key = "Options.encoding", Advanced = true, Label = "Encoding", Kind = NodeFieldKinds.Select, Default = "UTF-8", ShowWhen = new("Format", Delimited),
            Options = [.. Encodings(new("UTF-8", "UTF-8"), new("UTF-8-BOM", "UTF-8 with BOM"))] },
        new() { Key = "Options.numberColumns", Advanced = true, Label = "Number columns", Format = NodeFieldFormats.Columns, Placeholder = "Total, Tax", Tooltip = "Comma separated. Reads these columns as numbers", ShowWhen = new("Format", Delimited) },
        DecimalMark("Options.decimalSeparator", new("Format", Delimited)),
        new() { Key = "Options.dateColumns", Advanced = true, Label = "Date columns", Format = NodeFieldFormats.Columns, Placeholder = "OrderDate", Tooltip = "Comma separated. Reads these columns as dates", ShowWhen = new("Format", Delimited) },
        new() { Key = "Options.dateFormat", Advanced = true, Label = "Date format", Placeholder = "yyyy-MM-dd", ShowWhen = new("Format", Delimited) },
        new() { Key = "Options.hasHeader", Advanced = true, Label = "First row is a header", Kind = NodeFieldKinds.Bool, Default = true, ShowWhen = new("Format", Tabular) },
        new() { Key = "Options.trimWhitespace", Advanced = true, Label = "Trim whitespace", Kind = NodeFieldKinds.Bool, ShowWhen = new("Format", Tabular) },
        new() { Key = "Options.skipRows", Advanced = true, Label = "Skip leading rows", Kind = NodeFieldKinds.Number, ShowWhen = new("Format", Tabular) },
        new() { Key = "Options.nullValue", Advanced = true, Label = "Treat as empty", Placeholder = "NULL", ShowWhen = new("Format", Tabular) },
        new() { Key = "Options.dataRootPath", Label = "Records at path", Placeholder = "data.items", ShowWhen = new("Format", JsonFormats) },
        new() { Key = "Options.recordElement", Label = "Record element", Required = true, Placeholder = "Order", ShowWhen = new("Format", ["XML"]) },
        OnRowError("What to do when a row or the whole file cannot be read")
    ];

    private static WorkflowNodeDefinition Trigger(string type, string label, string icon, string tooltip, List<NodeField> fields) =>
        new() { Type = type, Label = label, Icon = icon, Tooltip = tooltip, Group = WorkflowNodeGroups.Triggers, Inputs = WorkflowPorts.None, Fields = fields, RunsWhenEmpty = true };

    private static WorkflowNodeDefinition Node(string type, string label, string icon, string group, string tooltip, List<NodeField> fields) =>
        new() { Type = type, Label = label, Icon = icon, Group = group, Tooltip = tooltip, Fields = fields, RunsWhenEmpty = group == WorkflowNodeGroups.Sources || type is "command" or "ssh" or "code" or Agent };

    private static string[] SwitchOutputs(JsonObject config) =>
        [.. (config["Cases"] as JsonArray ?? []).OfType<JsonObject>().Select(c => ConfigPath.ToText(c["Value"])).Where(v => v.Length > 0).Distinct(), Fallback];
}
