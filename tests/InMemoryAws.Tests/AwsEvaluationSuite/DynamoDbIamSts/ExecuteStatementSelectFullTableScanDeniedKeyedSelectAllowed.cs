// Translated from behavioral/dynamodb__iam__sts/check_execute_statement_select_full_table_scan_denied_keyed_select_allowed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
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

/// <summary>dynamodb__iam__sts.execute-statement-select-full-table-scan-denied-keyed-select-allowed</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementSelectFullTableScanDeniedKeyedSelectAllowed
{
    private const string Check = "execute-statement-select-full-table-scan-denied-keyed-select-allowed";

    private static readonly (string, string) TokenNotYet = ("InvalidClientTokenId", "The security token included in the request is invalid.");
    private static readonly (string, string) SessionNotYet = ("UnrecognizedClientException", "The security token included in the request is invalid.");

    /// <summary>
    /// An identity policy allowing dynamodb:PartiQLSelect on a table but denying it when
    /// dynamodb:FullTableScan is true blocks an ExecuteStatement SELECT with no key condition while leaving
    /// a SELECT keyed by the partition key allowed. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-iam.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.execute-statement-select-full-table-scan-denied-keyed-select-allowed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName("sim2real-xsvc-ddbql-fts-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" }],
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "pk", AttributeType = "S" }],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table }), "ResourceNotFoundException"));
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: 60);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = new Dictionary<string, AttributeValue> { ["pk"] = S("seed") } });

        var role = FidelityContext.UniqueName("sim2real-xsvc-ddbql-fts-");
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
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var policyName = "partiql-select-deny-full-table-scan";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "dynamodb:PartiQLSelect", ["Resource"] = tableArn },
                    new JsonObject
                    {
                        ["Effect"] = "Deny",
                        ["Action"] = "dynamodb:PartiQLSelect",
                        ["Resource"] = tableArn,
                        ["Condition"] = new JsonObject { ["Bool"] = new JsonObject { ["dynamodb:FullTableScan"] = "true" } },
                    }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policyName }),
            "NoSuchEntity"));

        var sts = ctx.Sts;
        var assumeNotYet = new HashSet<(string, string)>
        {
            ("AccessDenied", $"User: {caller.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}"),
        };
        var assumed = await RetryDenied(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-ddbql-"), 64),
                DurationSeconds = 3600,
            }),
            assumeNotYet,
            timeoutS: 90.0,
            description: "sts:AssumeRole on the freshly created role");
        var creds = assumed.Credentials;
        var principal = assumed.AssumedRoleUser.Arn;
        var s = ctx.DynamoClient(credentials: creds);

        var noGrantDenied = ("AccessDeniedException", $"User: {principal} is not authorized to perform: dynamodb:PartiQLSelect on resource: {tableArn} because no identity-based policy allows the dynamodb:PartiQLSelect action");
        var explicitDeny = ("AccessDeniedException", $"User: {principal} is not authorized to perform: dynamodb:PartiQLSelect on resource: {tableArn} with an explicit deny in an identity-based policy");

        // Keyed by the partition key: PartiQL plans this as a Query, never a full table scan, so the
        // Deny's condition does not match and the base Allow carries the call through.
        var keyed = await RetryDenied(
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{table}\" WHERE pk = ?",
                Parameters = [S("seed")],
            }),
            new HashSet<(string, string)> { TokenNotYet, SessionNotYet, noGrantDenied },
            timeoutS: 90.0,
            description: "keyed SELECT under the full-table-scan-deny policy");
        Ensure(
            Py.Equal(
                (keyed.Items ?? []),
                new List<Dictionary<string, AttributeValue>> { new Dictionary<string, AttributeValue> { ["pk"] = S("seed") } }),
            $"unexpected keyed SELECT result: {Py.Repr((keyed.Items ?? []))}");

        // No key condition at all: a full table scan, so the Deny's condition matches and overrides
        // the base Allow with an explicit deny, rather than the absent-grant denial above.
        await ExpectError(() => s.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = $"SELECT * FROM \"{table}\"" }), explicitDeny.Item1, explicitDeny.Item2);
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
