using System.Text;
using System.Text.Json;
using GenerateHandlers;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: GenerateHandlers <project-directory>");
    return 1;
}

var projectDir = args[0];
var serviceModelsDir = Path.Combine(projectDir, "ServiceModels");
var outputDir = Path.Combine(projectDir, "Http", "Handlers", "Generated");
var modelsDir = Path.Combine(projectDir, "Models");

Directory.CreateDirectory(outputDir);
Directory.CreateDirectory(modelsDir);

Console.WriteLine("Generating operation handlers from AWS service models...");

// Generate internal POCO types from service models
GenerateInternalTypes(
    Path.Combine(serviceModelsDir, "sqs-2012-11-05.normal.json"),
    "Sqs",
    "InMemoryAws.Sqs.Model",
    modelsDir);

GenerateInternalTypes(
    Path.Combine(serviceModelsDir, "sns-2010-03-31.normal.json"),
    "Sns",
    "InMemoryAws.Sns.Model",
    modelsDir);

GenerateInternalTypes(
    Path.Combine(serviceModelsDir, "eventbridge-2015-10-07.normal.json"),
    "EventBridge",
    "InMemoryAws.EventBridge.Model",
    modelsDir);

// Generate SQS handler (JSON protocol)
GenerateJsonProtocolHandler(
    Path.Combine(serviceModelsDir, "sqs-2012-11-05.normal.json"),
    "Sqs",
    "InMemoryAws.Sqs.Model",
    outputDir,
    asyncOperations: new HashSet<string>(StringComparer.Ordinal) { "ReceiveMessage" });

// Generate SQS's second wire protocol: SQS is awsQueryCompatible and still serves AWS Query
GenerateSqsQueryProtocol(
    Path.Combine(serviceModelsDir, "sqs-2012-11-05.normal.json"),
    "InMemoryAws.Sqs.Model",
    outputDir);

// Generate SNS handler (Query protocol)
GenerateQueryProtocolHandler(
    Path.Combine(serviceModelsDir, "sns-2010-03-31.normal.json"),
    "Sns",
    "InMemoryAws.Sns.Model",
    outputDir);

// Generate EventBridge handler (JSON protocol, json 1.1). EventBridge answers an empty list as
// "Rules": [] rather than leaving the member out, and a nested map sent empty as {}.
GenerateJsonProtocolHandler(
    Path.Combine(serviceModelsDir, "eventbridge-2015-10-07.normal.json"),
    "EventBridge",
    "InMemoryAws.EventBridge.Model",
    outputDir,
    writeEmptyResponseLists: true,
    // Its requests are checked against the model's constraints before they reach the client, except
    // PutEvents and PutPartnerEvents, which fail an entry in place instead of refusing the request;
    // a PutEvents entry's model constraints still refuse the request whole, so its validator is
    // written for EventBridgePutEventsValidation to call.
    validationServiceChecked: new HashSet<string>(StringComparer.Ordinal) { "PutEvents", "PutPartnerEvents" },
    validationUncheckedPatterns: new HashSet<string>(StringComparer.Ordinal) { "HeaderValue" },
    validationEnumOrder: new Dictionary<string, string[]>(StringComparer.Ordinal) { ["IncludeDetail"] = ["FULL", "NONE"] },
    validationExtraStructures: ["PutEventsRequestEntry"]);

// DynamoDB and DynamoDB Streams (JSON protocol, json 1.0). Their AttributeValue holds maps and
// lists of itself, so they use the shape-per-method generator, with AttributeValue read straight
// into the immutable DynamoValue the store keeps.
var attributeValue = new Dictionary<string, ShapeJsonCodeGenerator.CustomShape>(StringComparer.Ordinal)
{
    ["AttributeValue"] = new(
        "InMemoryAws.DynamoDb.DynamoValue",
        "InMemoryAws.DynamoDb.DynamoValueJson.Read",
        "InMemoryAws.DynamoDb.DynamoValueJson.Write",
        "InMemoryAws.DynamoDb.DynamoValueJson.Render"),
};

GenerateShapeJsonService(
    Path.Combine(serviceModelsDir, "dynamodb-2012-08-10.normal.json"),
    "DynamoDb",
    "InMemoryAws.DynamoDb.Model",
    "InMemoryAws.DynamoDb.InternalDynamoDbClient",
    modelsDir,
    outputDir,
    attributeValue,
    "InMemoryAws.DynamoDb.DynamoDbRequestChecks",
    // DynamoDB's own write requests carry a workload profile the model does not declare.
    new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PutRequest"] = "workloadProfileName=null",
        ["DeleteRequest"] = "workloadProfileName=null",
    });

GenerateShapeJsonService(
    Path.Combine(serviceModelsDir, "streams.dynamodb-2012-08-10.normal.json"),
    "DynamoDbStreams",
    "InMemoryAws.DynamoDbStreams.Model",
    "InMemoryAws.DynamoDb.InternalDynamoDbStreamsClient",
    modelsDir,
    outputDir,
    attributeValue);

// S3 (REST-XML protocol): models, XML serializers, the router and dispatcher, and the client base.
GenerateRestXmlService(Path.Combine(serviceModelsDir, "s3-2006-03-01.normal.json"), modelsDir, outputDir, Path.Combine(projectDir, "S3Client"));

// IAM and STS (AWS Query protocol): models, serializers, the operation switch, request validation and
// the client base.
GenerateQueryService(
    Path.Combine(serviceModelsDir, "iam-2010-05-08.normal.json"),
    "Iam",
    "InMemoryAws.Iam.Model",
    modelsDir,
    outputDir,
    Path.Combine(projectDir, "IamClient"),
    new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["policyScopeType"] = ["All", "Local", "AWS"],
        ["statusType"] = ["Expired", "Active", "Inactive"],
        ["EntityType"] = ["LocalManagedPolicy", "User", "AWSManagedPolicy", "Role", "Group"],
    });
GenerateQueryService(
    Path.Combine(serviceModelsDir, "sts-2011-06-15.normal.json"),
    "Sts",
    "InMemoryAws.Sts.Model",
    modelsDir,
    outputDir,
    Path.Combine(projectDir, "StsClient"),
    new Dictionary<string, string[]>(StringComparer.Ordinal));

Console.WriteLine("Code generation completed successfully!");
return 0;

static void GenerateQueryService(string modelPath, string serviceName, string modelNamespace, string modelsDir, string outputDir, string clientDir, IReadOnlyDictionary<string, string[]> enumOrder)
{
    Console.WriteLine($"  Processing {serviceName} (Query protocol, shape per method)...");

    using var doc = JsonDocument.Parse(File.ReadAllText(modelPath));
    var root = doc.RootElement;
    var generator = new QueryServiceCodeGenerator(serviceName, modelNamespace, root);
    // {Service}Validation words the clauses: IAM and STS state them each in their own way.
    var validation = new ModelValidationCodeGenerator(
        serviceName, modelNamespace, root.GetProperty("shapes"), root.GetProperty("operations"), new HashSet<string>(), new HashSet<string>(), enumOrder)
    {
        ClausesClass = $"{serviceName}Validation",
        AsciiClasses = true,
        // IAM's quotas on a policy's size leave its whitespace out.
        UncheckedMaxima = new HashSet<string> { "policyDocumentType" },
    };
    Directory.CreateDirectory(clientDir);
    File.WriteAllText(Path.Combine(modelsDir, $"{serviceName}Models.g.cs"), generator.GenerateModels());
    File.WriteAllText(Path.Combine(outputDir, $"{serviceName}QuerySerializers.g.cs"), generator.GenerateSerializers());
    File.WriteAllText(Path.Combine(outputDir, $"{serviceName}RequestValidation.g.cs"), validation.Generate());
    File.WriteAllText(Path.Combine(outputDir, $"{serviceName}WireProtocol.g.cs"), generator.GenerateDispatcher(validation.ValidatedOperations));
    File.WriteAllText(Path.Combine(clientDir, $"{serviceName}ClientBase.g.cs"), generator.GenerateClientBase());

    Console.WriteLine($"    Generated models, serializers, validation, dispatcher and client base for {serviceName}");
}

static void GenerateRestXmlService(string modelPath, string modelsDir, string outputDir, string clientDir)
{
    Console.WriteLine("  Processing S3 (REST-XML protocol)...");

    using var doc = JsonDocument.Parse(File.ReadAllText(modelPath));
    var generator = new RestXmlCodeGenerator(doc.RootElement);
    Directory.CreateDirectory(clientDir);
    File.WriteAllText(Path.Combine(modelsDir, "S3Models.g.cs"), generator.GenerateModels());
    File.WriteAllText(Path.Combine(outputDir, "S3XmlSerializers.g.cs"), generator.GenerateSerializers());
    File.WriteAllText(Path.Combine(outputDir, "S3WireProtocol.g.cs"), generator.GenerateWireProtocol());
    File.WriteAllText(Path.Combine(clientDir, "S3ClientBase.g.cs"), generator.GenerateClientBase());

    Console.WriteLine("    Generated models, serializers, router, dispatcher and client base for S3");
}

static void GenerateShapeJsonService(
    string modelPath,
    string serviceName,
    string modelNamespace,
    string clientType,
    string modelsDir,
    string outputDir,
    IReadOnlyDictionary<string, ShapeJsonCodeGenerator.CustomShape> customShapes,
    string? requestChecks = null,
    IReadOnlyDictionary<string, string>? unmodeledMembers = null)
{
    Console.WriteLine($"  Processing {serviceName} (JSON protocol, shape per method)...");

    using var doc = JsonDocument.Parse(File.ReadAllText(modelPath));
    var root = doc.RootElement;
    var generator = new ShapeJsonCodeGenerator(
        serviceName, modelNamespace, clientType, root.GetProperty("shapes"), root.GetProperty("operations"), customShapes, requestChecks, unmodeledMembers);

    File.WriteAllText(Path.Combine(modelsDir, $"{serviceName}Models.g.cs"), generator.GenerateModels());
    File.WriteAllText(Path.Combine(outputDir, $"{serviceName}JsonSerializers.g.cs"), generator.GenerateSerializers());
    File.WriteAllText(Path.Combine(outputDir, $"{serviceName}OperationDispatcher.g.cs"), generator.GenerateDispatcher());

    Console.WriteLine($"    Generated models, serializers and dispatcher for {serviceName}");
}

static void GenerateJsonProtocolHandler(string modelPath, string serviceName, string modelNamespace, string outputDir, bool writeEmptyResponseLists = false, IReadOnlySet<string>? validationServiceChecked = null, IReadOnlySet<string>? validationUncheckedPatterns = null, IReadOnlyDictionary<string, string[]>? validationEnumOrder = null, IReadOnlyCollection<string>? validationExtraStructures = null, IReadOnlySet<string>? asyncOperations = null)
{
    Console.WriteLine($"  Processing {serviceName} (JSON protocol)...");

    var json = File.ReadAllText(modelPath);
    using var doc = JsonDocument.Parse(json);
    var root = doc.RootElement;

    var operations = root.GetProperty("operations");
    var shapes = root.GetProperty("shapes");

    // The model's constraints, checked before a request reaches the client.
    IReadOnlyDictionary<string, string>? validated = null;
    if (validationServiceChecked is not null)
    {
        var validation = new ModelValidationCodeGenerator(serviceName, modelNamespace, shapes, operations, validationServiceChecked, validationUncheckedPatterns ?? new HashSet<string>(), validationEnumOrder ?? new Dictionary<string, string[]>(), validationExtraStructures);
        File.WriteAllText(Path.Combine(outputDir, $"{serviceName}RequestValidation.g.cs"), validation.Generate());
        validated = validation.ValidatedOperations;
    }

    // The operation switch behind {Service}WireProtocol, which both hosts call. SQS speaks two
    // protocols, so its JSON switch has its own name and file.
    if (serviceName == "Sqs")
    {
        GenerateJsonDispatcher(serviceName, modelNamespace, operations, outputDir, "TryDispatchJsonAsync", "SqsWireProtocol.Json.g.cs", validated, asyncOperations);
    }
    else
    {
        GenerateJsonDispatcher(serviceName, modelNamespace, operations, outputDir, "TryDispatch", $"{serviceName}WireProtocol.g.cs", validated, asyncOperations);
    }

    // Generate the serializers using the new generator
    var generator = new JsonCodeGenerator(serviceName, modelNamespace, shapes, writeEmptyResponseLists, keepEmptyNestedMaps: writeEmptyResponseLists);
    var serializersCode = generator.GenerateSerializers(operations);

    var outputPath = Path.Combine(outputDir, $"{serviceName}JsonSerializers.g.cs");
    File.WriteAllText(outputPath, serializersCode);

    Console.WriteLine($"    Generated JSON protocol handler and serializers for {serviceName}");
}

static void GenerateJsonDispatcher(string serviceName, string modelNamespace, JsonElement operations, string outputDir, string methodName, string fileName, IReadOnlyDictionary<string, string>? validated, IReadOnlySet<string>? asyncOperations = null)
{
    var hasAsync = asyncOperations is { Count: > 0 };
    var asyncHelpers = new List<string>();
    var code = new StringBuilder();
    code.AppendLine("// <auto-generated/>");
    code.AppendLine($"// Generated JSON protocol dispatcher for {serviceName}");
    code.AppendLine("#nullable enable");
    code.AppendLine();
    code.AppendLine("using System.Buffers;");
    code.AppendLine("using InMemoryAws.Http.Handlers;");
    code.AppendLine($"using {modelNamespace};");
    code.AppendLine();
    code.AppendLine("namespace InMemoryAws.Http;");
    code.AppendLine();
    code.AppendLine($"internal static partial class {serviceName}WireProtocol");
    code.AppendLine("{");
    code.AppendLine("    /// <summary>");
    code.AppendLine($"    /// Runs the {serviceName} operation named <paramref name=\"operation\"/> on the JSON <paramref name=\"body\"/> and");
    code.AppendLine($"    /// writes its JSON response. Returns the request id, or null (writing nothing) when {serviceName} has no such operation.");
    code.AppendLine("    /// </summary>");
    code.AppendLine(hasAsync
        ? $"    private static ValueTask<string?> {methodName}("
        : $"    private static string? {methodName}(");
    code.AppendLine("        string operation,");
    code.AppendLine("        ReadOnlyMemory<byte> body,");
    code.AppendLine($"        Internal{serviceName}Client client,");
    if (hasAsync)
    {
        code.AppendLine("        IBufferWriter<byte> output,");
        code.AppendLine("        CancellationToken cancellationToken)");
    }
    else
    {
        code.AppendLine("        IBufferWriter<byte> output)");
    }

    code.AppendLine("    {");
    code.AppendLine("        switch (operation)");
    code.AppendLine("        {");

    foreach (var operation in operations.EnumerateObject())
    {
        var opName = operation.Name;
        if (!operation.Value.TryGetProperty("input", out _))
        {
            continue;
        }

        if (hasAsync && asyncOperations!.Contains(opName))
        {
            asyncHelpers.Add(opName);
            code.AppendLine($"            case \"{opName}\":");
            code.AppendLine($"                return Dispatch{opName}JsonAsync(body, client, output, cancellationToken);");
            continue;
        }

        code.AppendLine($"            case \"{opName}\":");
        code.AppendLine("            {");
        code.AppendLine($"                var request = {serviceName}JsonSerializers.Deserialize{opName}Request(body);");
        if (validated is not null && validated.TryGetValue(opName, out var inputShape))
        {
            code.AppendLine("                var violations = new List<string>();");
            code.AppendLine($"                {serviceName}RequestValidation.Validate_{inputShape}(request, string.Empty, violations);");
            code.AppendLine("                AwsValidation.ThrowIfAny(violations);");
        }

        code.AppendLine($"                var response = client.{opName}(request);");
        code.AppendLine($"                {serviceName}JsonSerializers.Serialize{opName}Response(response, output);");
        code.AppendLine(hasAsync
            ? "                return new ValueTask<string?>(response.ResponseMetadata?.RequestId ?? WireResponse.NewRequestId());"
            : "                return response.ResponseMetadata?.RequestId ?? WireResponse.NewRequestId();");
        code.AppendLine("            }");
    }

    code.AppendLine("            default:");
    code.AppendLine(hasAsync
        ? "                return new ValueTask<string?>((string?)null);"
        : "                return null;");
    code.AppendLine("        }");
    code.AppendLine("    }");

    foreach (var opName in asyncHelpers)
    {
        code.AppendLine();
        code.AppendLine($"    private static async ValueTask<string?> Dispatch{opName}JsonAsync(");
        code.AppendLine("        ReadOnlyMemory<byte> body,");
        code.AppendLine($"        Internal{serviceName}Client client,");
        code.AppendLine("        IBufferWriter<byte> output,");
        code.AppendLine("        CancellationToken cancellationToken)");
        code.AppendLine("    {");
        code.AppendLine($"        var request = {serviceName}JsonSerializers.Deserialize{opName}Request(body);");
        if (validated is not null && validated.TryGetValue(opName, out var inputShape))
        {
            code.AppendLine("        var violations = new List<string>();");
            code.AppendLine($"        {serviceName}RequestValidation.Validate_{inputShape}(request, string.Empty, violations);");
            code.AppendLine("        AwsValidation.ThrowIfAny(violations);");
        }

        code.AppendLine($"        var response = await client.{opName}Async(request, cancellationToken).ConfigureAwait(false);");
        code.AppendLine($"        {serviceName}JsonSerializers.Serialize{opName}Response(response, output);");
        code.AppendLine("        return response.ResponseMetadata?.RequestId ?? WireResponse.NewRequestId();");
        code.AppendLine("    }");
    }

    code.AppendLine("}");

    File.WriteAllText(Path.Combine(outputDir, fileName), code.ToString());
}

static void GenerateSqsQueryProtocol(string modelPath, string modelNamespace, string outputDir)
{
    Console.WriteLine("  Processing Sqs (Query protocol)...");

    var json = File.ReadAllText(modelPath);
    using var doc = JsonDocument.Parse(json);
    var root = doc.RootElement;
    var operations = root.GetProperty("operations");

    // The JSON model carries no xmlNamespace; this is the one SQS has always answered Query in.
    var generator = new SqsQueryCodeGenerator(modelNamespace, "http://queue.amazonaws.com/doc/2012-11-05/", root.GetProperty("shapes"));
    File.WriteAllText(Path.Combine(outputDir, "SqsQuerySerializers.g.cs"), generator.GenerateSerializers(operations));
    File.WriteAllText(Path.Combine(outputDir, "SqsWireProtocol.Query.g.cs"), SqsQueryCodeGenerator.GenerateDispatcher(operations));

    Console.WriteLine("    Generated Query protocol dispatcher and serializers for Sqs");
}

static void GenerateQueryProtocolHandler(string modelPath, string serviceName, string modelNamespace, string outputDir)
{
    Console.WriteLine($"  Processing {serviceName} (Query protocol)...");

    var json = File.ReadAllText(modelPath);
    using var doc = JsonDocument.Parse(json);
    var root = doc.RootElement;

    var metadata = root.GetProperty("metadata");
    var operations = root.GetProperty("operations");
    var shapes = root.GetProperty("shapes");
    var xmlNamespace = metadata.GetProperty("xmlNamespace").GetString() ?? "";

    // The operation switch behind {Service}WireProtocol.Handle, which both hosts call
    GenerateQueryDispatcher(serviceName, modelNamespace, operations, outputDir);

    // Generate the serializers using the new generator
    var generator = new QueryCodeGenerator(serviceName, modelNamespace, xmlNamespace, shapes);
    var serializersCode = generator.GenerateSerializers(operations);

    var outputPath = Path.Combine(outputDir, $"{serviceName}QuerySerializers.g.cs");
    File.WriteAllText(outputPath, serializersCode);

    Console.WriteLine($"    Generated Query protocol handler and serializers for {serviceName}");
}

static void GenerateQueryDispatcher(string serviceName, string modelNamespace, JsonElement operations, string outputDir)
{
    var code = new StringBuilder();
    code.AppendLine("// <auto-generated/>");
    code.AppendLine($"// Generated AWS Query protocol dispatcher for {serviceName}");
    code.AppendLine("#nullable enable");
    code.AppendLine();
    code.AppendLine("using System.Buffers;");
    code.AppendLine("using InMemoryAws.Http.Handlers;");
    code.AppendLine($"using {modelNamespace};");
    code.AppendLine();
    code.AppendLine("namespace InMemoryAws.Http;");
    code.AppendLine();
    code.AppendLine($"internal static partial class {serviceName}WireProtocol");
    code.AppendLine("{");
    code.AppendLine("    /// <summary>");
    code.AppendLine($"    /// Runs the {serviceName} operation named <paramref name=\"action\"/> and writes its XML response.");
    code.AppendLine($"    /// Returns the request id, or null (writing nothing) when {serviceName} has no such operation.");
    code.AppendLine("    /// </summary>");
    code.AppendLine("    private static string? TryDispatch(");
    code.AppendLine("        string action,");
    code.AppendLine("        Dictionary<string, string> parameters,");
    code.AppendLine($"        Internal{serviceName}Client client,");
    code.AppendLine("        IBufferWriter<byte> output)");
    code.AppendLine("    {");
    code.AppendLine("        switch (action)");
    code.AppendLine("        {");

    foreach (var operation in operations.EnumerateObject())
    {
        var opName = operation.Name;
        if (!operation.Value.TryGetProperty("input", out _))
        {
            continue;
        }

        code.AppendLine($"            case \"{opName}\":");
        code.AppendLine("            {");
        code.AppendLine($"                var request = {serviceName}QuerySerializers.Deserialize{opName}Request(parameters);");
        code.AppendLine($"                var response = client.{opName}(request);");
        code.AppendLine("                var requestId = response.ResponseMetadata?.RequestId ?? WireResponse.NewRequestId();");
        code.AppendLine($"                {serviceName}QuerySerializers.Serialize{opName}Response(response, output, requestId);");
        code.AppendLine("                return requestId;");
        code.AppendLine("            }");
    }

    code.AppendLine("            default:");
    code.AppendLine("                return null;");
    code.AppendLine("        }");
    code.AppendLine("    }");
    code.AppendLine("}");

    File.WriteAllText(Path.Combine(outputDir, $"{serviceName}WireProtocol.g.cs"), code.ToString());
}

static void GenerateInternalTypes(string modelPath, string serviceName, string modelNamespace, string outputDir)
{
    Console.WriteLine($"  Generating internal types for {serviceName}...");

    var json = File.ReadAllText(modelPath);
    using var doc = JsonDocument.Parse(json);
    var root = doc.RootElement;

    var operations = root.GetProperty("operations");
    var shapes = root.GetProperty("shapes");

    var generator = new InternalTypeGenerator(serviceName, modelNamespace, shapes, operations);
    var code = generator.Generate();

    var outputPath2 = Path.Combine(outputDir, $"{serviceName}Models.g.cs");
    File.WriteAllText(outputPath2, code);

    Console.WriteLine($"    Generated internal types for {serviceName}");
}
