// Translated from behavioral/dynamodb/check_ddb_rbp_public_principal_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-public-principal-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpPublicPrincipalPolicyRejected
{
    private const string Check = "ddb-rbp-public-principal-policy-rejected";

    /// <summary>
    /// A policy granting Principal "*" with no condition is refused as unbounded access.
    /// Wire grades the error envelope; this grades that nothing was attached by the refused put and
    /// that the same statement scoped to the account is accepted on the same table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-public-principal-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-pub-"))).TableArn;
        var publicDoc = Doc(ctx, arn, ["dynamodb:GetItem"]);
        publicDoc["Statement"]![0]!["Principal"] = "*";

        var (code, msg) = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(publicDoc) }));
        Ensure(
            code == "ValidationException",
            $"a public-principal policy answered {Py.Repr(code)}; real AWS refuses unbounded access with " +
            "ValidationException");
        var expectedMsg =
            "Resource-based policy grants unbounded access in one or more elements. Please revise " +
            "the policy to ensure least-privilege form of access";
        Ensure(msg == expectedMsg, $"expected message {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
        var expectedNotFound = $"Resource-based policy not found for the provided ResourceArn: {arn}";
        // _get_policy_or_error: the (code, message) GetResourcePolicy raised.
        var notFound = await GetPolicyOrCode(ddb, arn);
        Ensure(
            notFound.Code == "PolicyNotFoundException",
            $"the refused public policy is attached anyway (GET answered {Py.Repr(notFound.Code)})");
        Ensure(notFound.Message == expectedNotFound, $"expected message {Py.Repr(expectedNotFound)}, got {Py.Repr(notFound.Message)}");
        var ctl = Doc(ctx, arn, ["dynamodb:GetItem"]);
        await PutPolicy(ddb, arn, ctl);
        var served = await GetPolicyOrCode(ddb, arn);
        Ensure(
            served.IsPolicy && SameMeaning(served.Document, ctl),
            $"control: the account-scoped policy must be accepted and served, GET answered {served.Repr()}");
    }
}
