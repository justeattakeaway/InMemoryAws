// Translated from behavioral/iam/check_service_role_at_root_path_reads_back_multi_statement_trust_and_two_attachments.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.service-role-at-root-path-reads-back-multi-statement-trust-and-two-attachments</summary>
[Category("AwsEvaluationSuite")]
public sealed class ServiceRoleAtRootPathReadsBackMultiStatementTrustAndTwoAttachments
{
    private const string Check = "service-role-at-root-path-reads-back-multi-statement-trust-and-two-attachments";

    // : IAM is eventually consistent: each read after a write converges within this bound and returns
    // : as soon as the expected value or refusal holds.
    private const int ConvergeS = 40;
    private const int MaxSessionS = 7200;
    private const string Description = "Service role f\u00fcr Aufgaben (ECS + Events)";

    /// <summary>
    /// A role at the root path reads back its ARN without a path segment, its raised MaxSessionDuration,
    /// Latin-1 description and two-statement trust document; two policies under different paths attach and
    /// detach one at a time, and everything is gone after delete.
    /// </summary>
    [Test]
    [DisplayName("iam.service-role-at-root-path-reads-back-multi-statement-trust-and-two-attachments")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var partition = await Partition(ctx);
        JsonNode? trustDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "TasksAndFunctions",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = new JsonArray("ecs-tasks.amazonaws.com", "lambda.amazonaws.com") },
                    ["Action"] = "sts:AssumeRole",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account } },
                },
                new JsonObject
                {
                    ["Sid"] = "Rules",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                }),
        };
        var roleName = FidelityContext.UniqueName("sim2real-behav-root-role-");
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustDoc),
            Description = Description,
            MaxSessionDuration = MaxSessionS,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var expectedRoleArn = $"arn:{partition}:iam::{ctx.Account}:role/{roleName}";
        Ensure(created.Arn == expectedRoleArn, $"CreateRole Arn {Py.Repr(created.Arn)} != {Py.Repr(expectedRoleArn)}");
        Ensure(created.Path == "/", $"CreateRole Path {Py.Repr(created.Path)}, expected the default '/'");

        // Two customer managed policies: one under its own nested path, one at the root path.
        var policyPath = $"/svc/{FidelityContext.UniqueName("pp-")}/";
        JsonNode? docs = new JsonObject
        {
            ["nested"] = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "Read",
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("s3:GetObject", "s3:ListBucket"),
                    ["Resource"] = new JsonArray($"arn:{partition}:s3:::sim2real-behav-*", $"arn:{partition}:s3:::sim2real-behav-*/*"),
                }),
            },
            ["root"] = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "Logs",
                    ["Effect"] = "Allow",
                    ["Action"] = "logs:PutLogEvents",
                    ["Resource"] = $"arn:{partition}:logs:*:{ctx.Account}:log-group:/sim2real/*",
                }),
            },
        };
        var arns = new Dictionary<string, (string Name, string Arn)>();
        foreach (var (label, path) in new[] { ("nested", policyPath), ("root", "/") })
        {
            var name = FidelityContext.UniqueName($"sim2real-behav-{label}-pol-");
            var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = name,
                PolicyDocument = Dumps(docs[label]),
                Path = path,
                Tags = [new IamTag { Key = "sim2real", Value = Check }],
            })).Policy.Arn;
            ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
            var expected = $"arn:{partition}:iam::{ctx.Account}:policy{path}{name}";
            Ensure(arn == expected, $"CreatePolicy ({label}) Arn {Py.Repr(arn)} != {Py.Repr(expected)}");
            arns[label] = (name, arn);
        }

        foreach (var (_, arn) in arns.Values)
        {
            await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = arn });
            ctx.OnCleanup(() => Ignore(
                () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = arn }),
                "NoSuchEntity"));
        }

        var both = arns.Values.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal).ToList();
        var attached = await Converge(() => Attached(iam, roleName), got => got.SequenceEqual(both));
        Ensure(attached.SequenceEqual(both), $"ListAttachedRolePolicies {Py.Repr(attached)}, expected exactly {Py.Repr(both)}");
        foreach (var (label, (_, arn)) in arns)
        {
            var count = await Converge(
                async () => (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy.AttachmentCount,
                c => c == 1);
            Ensure(count == 1, $"GetPolicy ({label}) AttachmentCount {Py.Repr(count)} after attach, expected 1");
        }

        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(role.Arn == expectedRoleArn, $"GetRole Arn {Py.Repr(role.Arn)} != {Py.Repr(expectedRoleArn)}");
        Ensure(role.Path == "/", $"GetRole Path {Py.Repr(role.Path)}, expected '/'");
        Ensure(role.MaxSessionDuration == MaxSessionS, $"GetRole MaxSessionDuration {Py.Repr(role.MaxSessionDuration)}, expected {MaxSessionS}");
        Ensure(role.Description == Description, $"GetRole Description {Py.Repr(role.Description)} != {Py.Repr(Description)}");
        var trust = PolicyDoc(role.AssumeRolePolicyDocument);
        var sent = Collapse(trustDoc);
        Ensure(Py.Equal(trust, sent), $"GetRole trust document {Py.Repr(trust)} != the document sent {Py.Repr(sent)}");

        // Detach the nested-path policy only: exactly the root-path policy stays attached.
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = arns["nested"].Arn });
        var remaining = await Converge(() => Attached(iam, roleName), got => got.SequenceEqual([arns["root"]]));
        Ensure(
            remaining.SequenceEqual([arns["root"]]),
            $"after one detach ListAttachedRolePolicies {Py.Repr(remaining)}, expected {Py.Repr(new List<(string, string)> { arns["root"] })}");

        var counts = new Dictionary<string, int>();
        foreach (var (label, (_, arn)) in arns)
        {
            counts[label] = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy.AttachmentCount!.Value;
        }

        Ensure(
            Py.Equal(counts, new Dictionary<string, int> { ["nested"] = 0, ["root"] = 1 }),
            $"AttachmentCount after one detach {Py.Repr(counts)}, expected nested 0 / root 1");
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = arns["root"].Arn });
        remaining = await Converge(() => Attached(iam, roleName), got => got.Count == 0);
        Ensure(remaining.Count == 0, $"after both detaches ListAttachedRolePolicies {Py.Repr(remaining)}, expected none");

        (string, string) got;
        foreach (var (label, (_, arn)) in arns)
        {
            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
            var gone = ("NoSuchEntity", $"Policy {arn} was not found.");
            got = Refusal(await EventualError(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })), 404);
            Ensure(got == gone, $"GetPolicy on the deleted {label} policy: expected {Py.Repr(gone)}, got {Py.Repr(got)}");
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        var roleGone = ("NoSuchEntity", $"The role with name {roleName} cannot be found.");
        got = Refusal(await EventualError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })), 404);
        Ensure(got == roleGone, $"GetRole on the deleted role: expected {Py.Repr(roleGone)}, got {Py.Repr(got)}");
        got = Refusal(await EventualError(() => iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = roleName, MaxSessionDuration = 3600 })), 404);
        Ensure(got == roleGone, $"UpdateRole on the deleted role: expected {Py.Repr(roleGone)}, got {Py.Repr(got)}");
    }

    /// <summary>
    /// The role's attached managed policies as a sorted list of (PolicyName, PolicyArn).
    /// </summary>
    private static async Task<List<(string, string)>> Attached(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        var found = new List<(string, string)>();
        await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = roleName }).Responses)
        {
            foreach (var p in (page.AttachedPolicies ?? []))
            {
                found.Add((p.PolicyName, p.PolicyArn));
            }
        }

        return found.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The caller's partition, taken from its own ARN — never a literal 'aws'.
    /// </summary>
    private static async Task<string> Partition(FidelityContext ctx)
    {
        var arn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var parts = arn.Split(":").ToList();
        Ensure(
            parts.Count > 2 && parts[0] == "arn" && !string.IsNullOrEmpty(parts[1]),
            $"GetCallerIdentity returned Arn {Py.Repr(arn)}, from which no partition can be read");
        return parts[1];
    }

    /// <summary>
    /// Re-read until ok(value) holds or the bound passes; return the last value read.
    /// </summary>
    private static async Task<T> Converge<T>(Func<Task<T>> probe, Func<T, bool> ok, int timeoutS = ConvergeS, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var value = await probe();

            if (ok(value) || FidelityTime.Monotonic() >= deadline)
            {
                return value;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// The error response of fn(); a call that still succeeds is retried until the bound passes (IAM's
    /// deletes propagate eventually), and a success at the deadline raises AssertionError.
    /// </summary>
    private static async Task<AmazonServiceException> EventualError<T>(Func<Task<T>> fn, int timeoutS = ConvergeS, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            T result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                return exc;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"expected the call to be rejected within {timeoutS}s, but it still succeeds: {Py.Repr(result)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// (code, message) of a refusal, after grading its HTTP status class (AWS answers `status`).
    /// </summary>
    private static (string, string) Refusal(AmazonServiceException resp, int status)
    {
        var err = resp;
        var gotStatus = (int)resp.StatusCode;
        Ensure(gotStatus / 100 == status / 100, $"expected HTTP {status / 100}xx for {Py.Repr(err.ErrorCode)}, got {Py.Repr(gotStatus)}");
        return (err.ErrorCode, err.Message);
    }

    /// <summary>
    /// A policy document as a comparable value: parsed from JSON (URL-decoded when IAM returns it encoded),
    /// each single-element list read as its one element and each list of strings as a sorted list: IAM
    /// treats both alike and may reorder a principal list.
    /// </summary>
    private static JsonNode? PolicyDoc(string? doc)
    {
        return doc is null ? null : Collapse(JsonNode.Parse(doc.TrimStart().StartsWith('%') ? Uri.UnescapeDataString(doc) : doc));
    }

    private static JsonNode? Collapse(JsonNode? value)
    {
        if (value is JsonArray list)
        {
            var items = list.Select(Collapse).ToList();
            if (items.Count == 1)
            {
                return items[0];
            }

            return JsonList(items.All(Py.IsString) ? items.OrderBy(i => i!.GetValue<string>(), StringComparer.Ordinal) : items);
        }

        if (value is JsonObject map)
        {
            return new JsonObject(map.Select(x => KeyValuePair.Create(x.Key, Collapse(x.Value)?.DeepClone())));
        }

        return value;
    }
}
