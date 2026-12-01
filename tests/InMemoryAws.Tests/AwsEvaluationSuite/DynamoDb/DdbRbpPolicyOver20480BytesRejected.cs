// Translated from behavioral/dynamodb/check_ddb_rbp_policy_over_20480_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-policy-over-20480-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpPolicyOver20480BytesRejected
{
    private const string Check = "ddb-rbp-policy-over-20480-bytes-rejected";

    /// <summary>
    /// A policy just under 20480 bytes is accepted; one just over it is refused and changes nothing.
    /// The constraint boundary, from both sides on one table: proves the cutoff is exactly 20480 bytes
    /// and that the near-limit document already served survives the oversized refusal untouched.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-policy-over-20480-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-size-"))).TableArn;
        var baseStatement = Doc(ctx, arn, ["dynamodb:GetItem"])["Statement"]![0]!.AsObject();
        var stmts = new List<JsonObject>();
        while (true)
        {
            // dict(base, Sid=..., Condition=...): base's keys in order, then the new ones.
            var s = (JsonObject)baseStatement.DeepClone();
            s["Sid"] = $"S{stmts.Count}";
            s["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/team"] = new string('t', 100) } };
            if (Dumps(Policy(stmts.Append(s)), compact: true).Length > 19800)
            {
                break;
            }

            stmts.Add(s);
        }

        var near = Policy(stmts);
        var over = Policy(stmts.Concat(Enumerable.Range(0, 5).Select(i =>
        {
            var copy = (JsonObject)stmts[0].DeepClone();
            copy["Sid"] = $"X{i}";
            return copy;
        })));
        var nearS = Dumps(near, compact: true);
        var overS = Dumps(over, compact: true);
        Ensure(nearS.Length < 20480 && 20480 < overS.Length, Py.Repr((nearS.Length, overS.Length)));

        var rev = await PutPolicy(ddb, arn, nearS);
        var (code, message) = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = overS }));
        Ensure(
            code == "ValidationException",
            $"a {overS.Length}-byte policy answered {Py.Repr(code)}; real AWS refuses anything over " +
            "20480 bytes with ValidationException");
        var expectedMessage = "One or more parameter values were invalid: Maximum policy size of 20480 bytes exceeded";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(held.RevisionId == rev, $"the refused oversized put changed the policy: {held.Repr()}");
        var heldCount = held.Document["Statement"]!.AsArray().Count;
        Ensure(
            heldCount == stmts.Count,
            $"the near-limit policy should keep {stmts.Count} statements, GET serves {heldCount}");
    }

    private static JsonObject Policy(IEnumerable<JsonObject> statements) => new()
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray([.. statements.Select(s => (JsonNode?)s.DeepClone())]),
    };
}
