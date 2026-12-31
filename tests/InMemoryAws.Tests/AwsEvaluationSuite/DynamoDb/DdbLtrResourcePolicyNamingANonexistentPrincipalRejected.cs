// Translated from behavioral/dynamodb/check_ddb_ltr_resource_policy_naming_a_nonexistent_principal_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-resource-policy-naming-a-nonexistent-principal-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrResourcePolicyNamingANonexistentPrincipalRejected
{
    private const string Check = "ddb-ltr-resource-policy-naming-a-nonexistent-principal-rejected";

    /// <summary>
    /// PutResourcePolicy naming an IAM user that does not yet exist is refused with ValidationException
    /// and attaches nothing; the identical call succeeds once that user exists, which is the ordering a
    /// stack granting a user access to a table it also creates depends on.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-resource-policy-naming-a-nonexistent-principal-rejected")]
    [KnownFidelityGap(FidelityGap.Other, "A policy's principals are only looked up in a cloud that has IAM users or roles, so that policies can name them without creating them; here the user it creates later would be the first")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-badpr-");
        var arn = (await DynamoDbPolicyEstate.MakeTable(ctx, name, Check)).TableArn;
        var userName = FidelityContext.UniqueName("sim2real-ddb-ltr-ghost-");
        var principal = $"arn:aws:iam::{ctx.Account}:user/{userName}";

        string Doc() => Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principal },
                ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem"),
                ["Resource"] = arn,
            }),
        });

        var (code, message) = await Error(
            () => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Doc() }),
            _ => "the call succeeded; real AWS rejects it");
        const string expectedInvalid = "One or more parameter values were invalid: Invalid principal in policy document.";
        Ensure(
            (code, message) == ("ValidationException", expectedInvalid),
            $"PutResourcePolicy naming the not-yet-created user {Py.Repr(principal)} answered " +
            $"({Py.Repr(code)}, {Py.Repr(message)}), expected ('ValidationException', {Py.Repr(expectedInvalid)})");

        (code, message) = await Error(
            () => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }),
            _ => "the call succeeded; real AWS rejects it");
        var expectedNotFound = $"Resource-based policy not found for the provided ResourceArn: {arn}";
        Ensure(
            (code, message) == ("PolicyNotFoundException", expectedNotFound),
            $"after the refused put, GetResourcePolicy answered ({Py.Repr(code)}, {Py.Repr(message)}); expected " +
            $"('PolicyNotFoundException', {Py.Repr(expectedNotFound)}) (nothing may have been attached)");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var rev = (await RetryPastInvalidPrincipal(
            () => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Doc() }))).RevisionId;

        var got = await SqsRoleChecks.Poll(
            async () =>
            {
                var (response, error) = await FidelityContext.Capture(
                    () => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
                return error is null || error.Code == "PolicyNotFoundException" ? response?.RevisionId : throw error.Exception;
            },
            r => r is not null,
            timeoutS: 120.0);
        Ensure(got == rev, $"policy RevisionId is {Py.Repr(got)}, the put returned {Py.Repr(rev)}");
    }

    /// <summary>
    /// fn(), retried while IAM's own eventual consistency still serves the principal as unresolvable.
    /// </summary>
    private static async Task<T> RetryPastInvalidPrincipal<T>(Func<Task<T>> fn, double timeoutS = 60.0, double intervalS = 3.0)
        where T : class
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AwsError? last = null;
        while (FidelityTime.Monotonic() < deadline)
        {
            var (response, error) = await FidelityContext.Capture(fn);
            if (error is null)
            {
                return response!;
            }

            if (error.Code != "ValidationException" || error.Message?.Contains("principal", StringComparison.OrdinalIgnoreCase) != true)
            {
                throw error.Exception;
            }

            last = error;
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"the just-created user never became a resolvable principal in time: {last}");
    }
}
