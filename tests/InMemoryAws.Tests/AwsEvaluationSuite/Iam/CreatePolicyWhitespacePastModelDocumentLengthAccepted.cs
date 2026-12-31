// Translated from behavioral/iam/check_create_policy_whitespace_past_model_document_length_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-policy-whitespace-past-model-document-length-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreatePolicyWhitespacePastModelDocumentLengthAccepted
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedPolicyDocument = "";

    private const string Check = "create-policy-whitespace-past-model-document-length-accepted";

    private const int ModelLength = 131_072;
    private static readonly JsonNode? Statements = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "sqs:DeleteQueue", ["Resource"] = "*" }),
    };

    /// <summary>
    /// CreatePolicy stores whitespace-padded 131072- and 131073-character documents, since its size quota
    /// ignores whitespace; dense content over the quota is LimitExceeded, an empty document is
    /// ValidationError, and neither is created.
    /// </summary>
    [Test]
    [DisplayName("iam.create-policy-whitespace-past-model-document-length-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var uncheckedValue = ctx.Iam;
        var path = $"/{FidelityContext.UniqueName("sim2real-behav-pwl-")}/";
        var arn = $"arn:aws:iam::{ctx.Account}:policy{path}";
        List<Tag> tag = [new Tag { Key = "sim2real", Value = Check }];
        var names = new[] { "at", "past", "dense", "empty" }.ToDictionary(k => k, k => FidelityContext.UniqueName($"sim2real-behav-pwl-{k}-"));

        foreach (var name in names.Values)
        {
            ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn + name }), "NoSuchEntity"));
        }

        foreach (var (key, length) in new[] { ("at", ModelLength), ("past", ModelLength + 1) })
        {
            var document = Padded(length);
            Ensure(document.Length == length, $"construction: document is {document.Length} characters");
            var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = names[key],
                Path = path,
                PolicyDocument = document,
                Tags = tag,
            })).Policy;
            Ensure(created.Arn == arn + names[key], $"{length}-character policy ARN: {Py.Repr(created.Arn)}");
            PolicyVersion stored = (await ReadNew(() => iam.GetPolicyVersionAsync(new GetPolicyVersionRequest
            {
                PolicyArn = arn + names[key],
                VersionId = "v1",
            }))).PolicyVersion;
            Ensure(Py.Equal(Document(stored.Document), Statements), $"{length}-character document read back as {Py.Repr(Document(stored.Document))}");
        }

        var (code, message) = await Refusal(() => iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = names["dense"],
            Path = path,
            PolicyDocument = new string('x', ModelLength + 1),
            Tags = tag,
        }));
        Ensure(code == "LimitExceeded", $"131073 significant characters gave {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(Py.FullMatch(@"Cannot exceed quota for PolicySize: \d+", message).Success, $"message: {Py.Repr(message)}");

        (code, message) = await Refusal(() => uncheckedValue.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = names["empty"],
            Path = path,
            PolicyDocument = RefusedPolicyDocument,
            Tags = tag,
        }));
        Ensure(code == "ValidationError", $"an empty document gave {Py.Repr(code)}: {Py.Repr(message)}");
        var expected = "The specified value for policyDocument is invalid. It must contain only printable ASCII characters.";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");

        foreach (var key in new[] { "dense", "empty" })
        {
            (code, message) = await Refusal(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn + names[key] }));
            Ensure(code == "NoSuchEntity", $"reading the refused {key} policy gave {Py.Repr(code)}: {Py.Repr(message)}");
        }

        var want = new[] { names["at"], names["past"] }.Order(StringComparer.Ordinal).ToList();
        var listed = await ListedUntil(ctx, iam, path, want);
        Ensure(listed.SequenceEqual(want), $"policies under the run's path: {Py.Repr(listed)}");
    }

    /// <summary>
    /// The statement document with spaces after its opening brace, `total` characters long.
    /// </summary>
    private static string Padded(int total)
    {
        var compact = DumpsCompact(Statements);
        return "{" + (new string(' ', total - compact.Length)) + compact[1..];
    }

    /// <summary>
    /// (code, message) of the ClientError `fn` raises; an unexpected success raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

    /// <summary>
    /// `read()`, retried while a just-created policy is not yet visible (NoSuchEntity).
    /// </summary>
    private static async Task<T> ReadNew<T>(Func<Task<T>> read, int attempts = 6)
    {
        foreach (var attempt in Enumerable.Range(0, attempts))
        {
            try
            {
                return await read();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity" || attempt == attempts - 1)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
            }
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// Policy names under `path`, re-read until they equal `want` or the wait runs out.
    /// </summary>
    private static async Task<List<string>> ListedUntil(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string path, List<string> want)
    {
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 30.0 : Math.Max(5.0, Math.Min(30.0, left!.Value - 60)));

        while (true)
        {
            var found = new List<string>();
            await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local", PathPrefix = path }).Responses)
            {
                foreach (var p in (page.Policies ?? []))
                {
                    found.Add(p.PolicyName);
                }
            }

            var listed = found.Order(StringComparer.Ordinal).ToList();

            if (listed.SequenceEqual(want) || FidelityTime.Monotonic() > deadline)
            {
                return listed;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
