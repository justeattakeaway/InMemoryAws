// Translated from behavioral/dynamodb/check_ddb_rbp_foreign_service_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-foreign-service-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpForeignServiceActionRejected
{
    private const string Check = "ddb-rbp-foreign-service-action-rejected";

    /// <summary>
    /// A table policy naming another service's action (s3:GetObject) is refused with the exact
    /// ValidationException message and attaches nothing; the identical statement with a dynamodb
    /// action is accepted and served, pinning the rejection to the action's service.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-foreign-service-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-svc-"))).TableArn;
        var (code, message) = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = arn,
            Policy = Dumps(Doc(ctx, arn, ["s3:GetObject"])),
        }));
        var expectedMessage =
            "One or more parameter values were invalid: Invalid policy document: Action field " +
            "includes AWS services that are inconsistent with specified vendor";
        Ensure(
            code == "ValidationException" && message == expectedMessage,
            $"a table policy naming s3:GetObject answered ({Py.Repr(code)}, {Py.Repr(message)}), expected " +
            $"('ValidationException', {Py.Repr(expectedMessage)})");
        var notFound = await GetPolicyOrCode(ddb, arn);
        var expectedNotFound = $"Resource-based policy not found for the provided ResourceArn: {arn}";
        Ensure(
            notFound.Error == ("PolicyNotFoundException", expectedNotFound),
            $"the refused policy is attached anyway, GET answered {notFound.ReprWithMessage()}, expected " +
            $"('PolicyNotFoundException', {Py.Repr(expectedNotFound)})");
        var ctl = Doc(ctx, arn, ["dynamodb:GetItem"]);
        await PutPolicy(ddb, arn, ctl);
        var served = await GetPolicyOrCode(ddb, arn);
        Ensure(
            served.IsPolicy && SameMeaning(served.Document, ctl),
            $"control: the same statement with a dynamodb action must be accepted and served, GET answered {served.ReprWithMessage()}");
    }
}
