// Translated from behavioral/dynamodb/check_ddb_rbp_identical_re_put_keeps_the_revision_and_a_change_mints_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-identical-re-put-keeps-the-revision-and-a-change-mints-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpIdenticalRePutKeepsTheRevisionAndAChangeMintsOne
{
    private const string Check = "ddb-rbp-identical-re-put-keeps-the-revision-and-a-change-mints-one";

    /// <summary>
    /// Re-putting the identical resource policy keeps its RevisionId and a changed one mints a new id,
    /// so callers re-applying the same document (as IaC does) keep optimistic concurrency.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-identical-re-put-keeps-the-revision-and-a-change-mints-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-rev-"))).TableArn;
        var first = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:PutItem"]);
        var second = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:Query"]);

        var rev1 = await PutPolicy(ddb, arn, first);
        var rev1Again = await PutPolicy(ddb, arn, first);
        Ensure(
            rev1Again == rev1,
            $"re-putting the identical document minted revision {Py.Repr(rev1Again)}; the stored policy " +
            $"did not change, so its revision must stay {Py.Repr(rev1)}");
        var rev2 = await PutPolicy(ddb, arn, second);
        Ensure(rev2 != rev1, $"a changed document kept the old revision {Py.Repr(rev1)}");
        var got = await GetPolicyOrCode(ddb, arn);
        Ensure(got.RevisionId == rev2, $"GET serves {Py.Repr(got.RevisionId)}, expected {Py.Repr(rev2)}");
        Ensure(SameMeaning(got.Document, second), $"after the change GET serves {Py.Repr(got.Policy)}, expected the second document");
    }
}
