// Translated from behavioral/iam/check_tag_user_fifty_tag_cap_overwrite_does_not_consume_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-user-fifty-tag-cap-overwrite-does-not-consume-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagUserFiftyTagCapOverwriteDoesNotConsumeIt
{
    /// <summary>
    /// A user holds at most 50 tags; re-tagging an existing key to a new value never counts against that
    /// cap, and the 51st distinct key is refused while the 50 already set survive.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-user-fifty-tag-cap-overwrite-does-not-consume-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-tagcap-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var first49 = Enumerable.Range(0, 49).Select(i => new Tag { Key = $"sim2real-k{i}", Value = "v0" }).ToList();
        await iam.TagUserAsync(new TagUserRequest { UserName = userName, Tags = first49 });

        var listed = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(listed.Count == 49, $"expected 49 tags after the first batch, got {listed.Count}");

        // positive control: re-tagging an existing key overwrites its value without growing the count.
        await iam.TagUserAsync(new TagUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real-k0", Value = "v1" }] });
        listed = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(listed.Count == 49, $"expected the overwrite to leave the count at 49, got {listed.Count}");
        Ensure(listed["sim2real-k0"] == "v1", $"expected sim2real-k0 overwritten to 'v1', got {Py.Repr(listed["sim2real-k0"])}");

        // the 50th distinct key reaches the cap exactly.
        await iam.TagUserAsync(new TagUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real-k49", Value = "v0" }] });
        listed = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(listed.Count == 50, $"expected exactly 50 tags at the cap, got {listed.Count}");

        // a 51st distinct key is refused, and the 50 already set are left exactly as they were.
        var (code, message) = await Error(() => iam.TagUserAsync(new TagUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "sim2real-k50", Value = "v0" }],
        }));
        Ensure(code == "LimitExceeded", $"expected LimitExceeded tagging a 51st key, got {Py.Repr(code)}");
        var expectedMessage = "The number of tags has reached the maximum limit.";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        var listedAfter = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(listedAfter.Count == 50, $"expected the refused call to leave 50 tags in place, got {listedAfter.Count}");
        Ensure(!listedAfter.ContainsKey("sim2real-k50"), "the refused 51st key must not appear on the user");
        Ensure(
            listedAfter["sim2real-k0"] == "v1",
            $"expected the earlier overwrite of sim2real-k0 to survive the refused call, got {Py.Repr(listedAfter["sim2real-k0"])}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
