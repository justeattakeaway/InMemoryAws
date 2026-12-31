// Translated from behavioral/dynamodb__iam__sts/check_execute_statement_partiql_select_index_qualified_scoped_to_index_arn_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.execute-statement-partiql-select-index-qualified-scoped-to-index-arn-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementPartiqlSelectIndexQualifiedScopedToIndexArnDenied
{
    private const string Check = "execute-statement-partiql-select-index-qualified-scoped-to-index-arn-denied";

    private static readonly (string, string) TokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");
    private static readonly (string, string) SessionNotYet = ("UnrecognizedClientException", "The security token included in the request is invalid.");

    /// <summary>
    /// A table-ARN PartiQLSelect grant lets an unqualified ExecuteStatement SELECT succeed but denies the
    /// same SELECT qualified by the table's index; an index-ARN grant reverses which succeeds. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.execute-statement-partiql-select-index-qualified-scoped-to-index-arn-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName("sim2real-xsvc-ddbql-ix-");
        var indexName = "gsi1";
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = 
            [
                new AttributeDefinition { AttributeName = "pk", AttributeType = "S" },
                new AttributeDefinition { AttributeName = "gsi_pk", AttributeType = "S" },
            ],
            GlobalSecondaryIndexes = 
            [
                new GlobalSecondaryIndex
                {
                    IndexName = indexName,
                    KeySchema = [new KeySchemaElement { AttributeName = "gsi_pk", KeyType = "HASH" }],
                    Projection = new Projection { ProjectionType = "ALL" },
                },
            ],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: 60);

        var deadline = FidelityTime.Monotonic() + 120.0;

        TableDescription desc = default!;
        while (true)
        {
            desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table;
            var gsiStatuses = (desc.GlobalSecondaryIndexes ?? []).ToDictionary(g => g.IndexName, g => g.IndexStatus.Value);

            if (gsiStatuses.GetValueOrDefault(indexName) == "ACTIVE")
            {
                break;
            }

            Ensure(FidelityTime.Monotonic() < deadline, $"index never became ACTIVE: {Py.Repr(gsiStatuses)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var tableArn = desc.TableArn;
        var indexArn = $"{tableArn}/index/{indexName}";

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue> { ["pk"] = S("seed"), ["gsi_pk"] = S("seed") },
        });

        var roleTable = FidelityContext.UniqueName("sim2real-xsvc-ddbql-ixt-");
        var roleIndex = FidelityContext.UniqueName("sim2real-xsvc-ddbql-ixi-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };

        var roleTableArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleTable,
            AssumeRolePolicyDocument = Dumps(trust),
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleTable }), "NoSuchEntity"));
        var policyTable = "partiql-select-table-arn-only";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleTable,
            PolicyName = policyTable,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "dynamodb:PartiQLSelect",
                    ["Resource"] = tableArn,
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleTable, PolicyName = policyTable }),
            "NoSuchEntity"));

        var roleIndexArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleIndex,
            AssumeRolePolicyDocument = Dumps(trust),
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleIndex }), "NoSuchEntity"));
        var policyIndex = "partiql-select-index-arn-only";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleIndex,
            PolicyName = policyIndex,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "dynamodb:PartiQLSelect",
                    ["Resource"] = indexArn,
                }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleIndex, PolicyName = policyIndex }),
            "NoSuchEntity"));

        var sts = ctx.Sts;

        async Task<AssumeRoleResponse> AssumeRole(string roleArn)
        {
            var assumeNotYet = new HashSet<(string, string)>
            {
                ("AccessDenied", $"User: {caller.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}"),
            };
            return await RetryDenied(
                () => sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-ddbql-"), 64),
                    DurationSeconds = 3600,
                }),
                assumeNotYet,
                timeoutS: 90.0,
                description: "sts:AssumeRole on the freshly created role");
        }

        (AmazonDynamoDBClient, string) ClientFor(AssumeRoleResponse assumed)
        {
            var creds = assumed.Credentials;
            return (ctx.DynamoClient(credentials: creds), assumed.AssumedRoleUser.Arn);
        }

        (string, string) Denied(string principal, string action, string resourceArn)
        {
            return ("AccessDeniedException", $"User: {principal} is not authorized to perform: {action} on resource: {resourceArn} because no identity-based policy allows the {action} action");
        }

        // Table-ARN-scoped role: unqualified SELECT succeeds, the index-qualified SELECT is denied
        // naming the index's own ARN.
        var assumedT = await AssumeRole(roleTableArn);
        var (sT, principalT) = ClientFor(assumedT);
        var tableDeniedT = Denied(principalT, "dynamodb:PartiQLSelect", tableArn);
        var indexDeniedT = Denied(principalT, "dynamodb:PartiQLSelect", indexArn);

        var unqualified = await RetryDenied(
            () => sT.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{table}\" WHERE pk = ?",
                Parameters = [S("seed")],
            }),
            new HashSet<(string, string)> { TokenNotYet, SessionNotYet, tableDeniedT },
            timeoutS: 90.0,
            description: "unqualified SELECT under the table-ARN-scoped policy");
        Ensure(
            Py.Equal(
                (unqualified.Items ?? []),
                new List<Dictionary<string, AttributeValue>>
                {
                    new Dictionary<string, AttributeValue> { ["pk"] = S("seed"), ["gsi_pk"] = S("seed") },
                }),
            $"unexpected unqualified SELECT result: {Py.Repr((unqualified.Items ?? []))}");
        await ExpectError(
            () => sT.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{table}\".\"{indexName}\" WHERE gsi_pk = ?",
                Parameters = [S("seed")],
            }),
            indexDeniedT.Item1, indexDeniedT.Item2);

        // Index-ARN-scoped role: the index-qualified SELECT succeeds, the unqualified one on the
        // table itself is denied naming the table's own ARN.
        var assumedI = await AssumeRole(roleIndexArn);
        var (sI, principalI) = ClientFor(assumedI);
        var tableDeniedI = Denied(principalI, "dynamodb:PartiQLSelect", tableArn);
        var indexDeniedI = Denied(principalI, "dynamodb:PartiQLSelect", indexArn);

        var qualified = await RetryDenied(
            () => sI.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{table}\".\"{indexName}\" WHERE gsi_pk = ?",
                Parameters = [S("seed")],
            }),
            new HashSet<(string, string)> { TokenNotYet, SessionNotYet, indexDeniedI },
            timeoutS: 90.0,
            description: "index-qualified SELECT under the index-ARN-scoped policy");
        Ensure(
            Py.Equal(
                (qualified.Items ?? []),
                new List<Dictionary<string, AttributeValue>>
                {
                    new Dictionary<string, AttributeValue> { ["pk"] = S("seed"), ["gsi_pk"] = S("seed") },
                }),
            $"unexpected index-qualified SELECT result: {Py.Repr((qualified.Items ?? []))}");
        await ExpectError(
            () => sI.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{table}\" WHERE pk = ?",
                Parameters = [S("seed")],
            }),
            tableDeniedI.Item1, tableDeniedI.Item2);
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; raises if the call unexpectedly succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"call was expected to be DENIED but succeeded: {Py.Repr(result)}");

    private static async Task ExpectError<T>(Func<Task<T>> fn, string code, string message)
    {
        var (gotCode, gotMessage) = await Error(fn);
        Ensure(gotCode == code, $"expected {Py.Repr(code)}, got {Py.Repr(gotCode)} ({Py.Repr(gotMessage)})");
        Ensure(gotMessage == message, $"unexpected message {Py.Repr(gotMessage)}");
    }

    /// <summary>
    /// Retry fn() only while it raises one of the exact `not_yet` (code, message) pairs that IAM
    /// role/policy propagation answers; the bounded retry at first use IS the wait.
    /// </summary>
    private static async Task<T> RetryDenied<T>(Func<Task<T>> fn, IReadOnlyCollection<(string, string)> notYet, double timeoutS = 90.0, double intervalS = 3.0, string description = "call")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var pair = (err.ErrorCode, err.Message);

                if (!notYet.Contains(pair) || FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"{description} failed with {Py.Repr(err.ErrorCode)}: {Py.Repr(err.Message)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }
}
