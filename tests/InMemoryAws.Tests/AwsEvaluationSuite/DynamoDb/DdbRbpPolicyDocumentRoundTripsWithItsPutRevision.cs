// Translated from behavioral/dynamodb/check_ddb_rbp_policy_document_round_trips_with_its_put_revision.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-policy-document-round-trips-with-its-put-revision</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpPolicyDocumentRoundTripsWithItsPutRevision
{
    private const string Check = "ddb-rbp-policy-document-round-trips-with-its-put-revision";

    /// <summary>
    /// A two-statement policy (an Allow and a conditioned Deny, each with its own Sid) round-trips
    /// by meaning through PutResourcePolicy and GetResourcePolicy, which also serves the RevisionId
    /// the put minted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-policy-document-round-trips-with-its-put-revision")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-rt-"));
        var arn = table.TableArn;
        var doc = Doc(
            ctx,
            arn,
            ["dynamodb:GetItem", "dynamodb:PutItem", "dynamodb:UpdateItem", "dynamodb:DeleteItem"],
            sid: "allowItemActions");
        var deny = Doc(ctx, arn, ["dynamodb:DeleteItem"], effect: "Deny", sid: "denyDeleteOffHours")["Statement"]![0]!.DeepClone().AsObject();
        deny["Condition"] = new JsonObject { ["Bool"] = new JsonObject { ["aws:SecureTransport"] = "false" } };
        doc["Statement"]!.AsArray().Add(deny);

        var rev = await PutPolicy(ddb, arn, doc);
        var got = await GetPolicyOrCode(ddb, arn);
        Ensure(got.IsPolicy, $"GetResourcePolicy after a settled put answered {got.Repr()}");
        Ensure(
            got.RevisionId == rev,
            $"PutResourcePolicy returned revision {Py.Repr(rev)} but GetResourcePolicy serves " +
            $"{Py.Repr(got.RevisionId)}");
        var stored = got.Document;
        Ensure(
            SameMeaning(stored, doc),
            $"the stored policy {Py.Repr(Repr(stored))} does not mean the policy that was put {Py.Repr(Repr(doc))}");
        var sids = stored["Statement"]!.AsArray().Select(s => s!["Sid"]?.GetValue<string>() ?? "").Order(StringComparer.Ordinal).ToList();
        Ensure(
            sids.SequenceEqual(["allowItemActions", "denyDeleteOffHours"]),
            $"the stored statements carry Sids {Py.Repr(sids)}, expected both declared Sids");
    }
}
