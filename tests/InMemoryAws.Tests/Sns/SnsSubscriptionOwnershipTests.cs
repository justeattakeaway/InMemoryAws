using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using InMemoryAws.Http;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace InMemoryAws.Tests.Sns;

/// <summary>
/// Subscriptions whose owner isn't the topic's account, in clouds served side by side, and what stays as it was for a cloud
/// on its own. What a user of the server sees is in <c>CrossAccountSubscriptionTests</c> of the server's tests.
/// </summary>
public sealed class SnsSubscriptionOwnershipTests : IDisposable
{
    private const string TopicAccount = "222222222222";
    private const string SubscriberAccount = "111111111111";
    private const string Topic = $"arn:aws:sns:us-east-1:{TopicAccount}:news";
    private const string Queue = $"arn:aws:sqs:us-east-1:{SubscriberAccount}:inbox";
    private const string Endpoint = "https://example.test/webhook";

    private readonly FakeTimeProvider _time = new();
    private readonly RecordingHttpHandler _endpoint = new();
    private readonly HttpClient _http;
    private readonly AwsAccounts _accounts = new();
    private readonly InMemoryAwsCloud _topicCloud;
    private readonly AmazonSimpleNotificationServiceClient _topicSns;
    private readonly AmazonSimpleNotificationServiceClient _subscriberSns;

    public SnsSubscriptionOwnershipTests()
    {
        _http = new HttpClient(_endpoint);
        _topicCloud = Cloud(TopicAccount);
        _topicSns = Sns(_topicCloud);
        _subscriberSns = Sns(Cloud(SubscriberAccount));
    }

    public void Dispose()
    {
        _topicSns.Dispose();
        _subscriberSns.Dispose();
        _http.Dispose();
        _endpoint.Dispose();
    }

    [Test]
    public async Task ADeletedSubscriptionIsForgottenAfter72Hours()
    {
        var subscription = await SubscribeAndConfirmAsync();
        await _topicSns.UnsubscribeAsync(subscription);
        var token = await TokenAsync("UnsubscribeConfirmation");

        _time.Advance(TimeSpan.FromHours(72) - TimeSpan.FromSeconds(1));
        (await ListAsync()).ShouldBe(["Deleted"]);
        (await _subscriberSns.SubscribeAsync(Topic, "https", Endpoint)).SubscriptionArn.ShouldBe(subscription);

        _time.Advance(TimeSpan.FromSeconds(1));
        (await ListAsync()).ShouldBeEmpty();
        ((await _subscriberSns.ListSubscriptionsAsync()).Subscriptions ?? []).ShouldBeEmpty();
        await Should.ThrowAsync<InvalidParameterException>(() => _subscriberSns.ConfirmSubscriptionAsync(Topic, token));
        (await _subscriberSns.SubscribeAsync(Topic, "https", Endpoint)).SubscriptionArn.ShouldBe("pending confirmation");
    }

    [Test]
    public async Task AForgottenSubscriptionNoLongerLimitsTheSizeOfTheTopicsMessages()
    {
        await _topicSns.UnsubscribeAsync(await SubscribeAndConfirmAsync());

        await Should.ThrowAsync<InvalidParameterException>(() => _topicSns.SetTopicAttributesAsync(Topic, "MaximumMessageSize", "524288"));
        _time.Advance(TimeSpan.FromHours(72));

        await _topicSns.SetTopicAttributesAsync(Topic, "MaximumMessageSize", "524288");
    }

    [Test]
    public async Task ForgottenSubscriptionsLeaveRoomOnATopicOfLargeMessages()
    {
        await CreateTopicAsync();
        await _topicSns.SetTopicAttributesAsync(Topic, "MaximumMessageSize", "524288");
        for (var i = 0; i < 100; i++)
        {
            await _topicSns.UnsubscribeAsync((await _subscriberSns.SubscribeAsync(Topic, "sqs", $"arn:aws:sqs:us-east-1:{SubscriberAccount}:q{i}")).SubscriptionArn);
        }

        await Should.ThrowAsync<InvalidParameterException>(() => _subscriberSns.SubscribeAsync(Topic, "sqs", Queue));
        _time.Advance(TimeSpan.FromHours(72));
        await _subscriberSns.SubscribeAsync(Topic, "sqs", Queue);

        (await ListAsync()).ShouldHaveSingleItem().ShouldStartWith(Topic);
        _topicCloud.TryGetTopicByArn(Topic, out var topic).ShouldBeTrue();
        topic.Subscriptions.ShouldHaveSingleItem();
    }

    [Test]
    [Arguments(99)]
    [Arguments(100)]
    public async Task AQueuesOwnerTakesThePlaceOfAPendingSubscriptionOnlyIfThereIsRoom(int others)
    {
        await CreateTopicAsync();
        for (var i = 0; i < others; i++)
        {
            await _topicSns.SubscribeAsync(Topic, "sqs", $"arn:aws:sqs:us-east-1:{TopicAccount}:q{i}");
        }

        var pending = (await _topicSns.SubscribeAsync(new SubscribeRequest(Topic, "sqs", Queue) { ReturnSubscriptionArn = true })).SubscriptionArn;
        await _topicSns.SetTopicAttributesAsync(Topic, "MaximumMessageSize", "524288");

        if (others < 100)
        {
            (await _subscriberSns.SubscribeAsync(Topic, "sqs", Queue)).SubscriptionArn.ShouldNotBe(pending);
            return;
        }

        await Should.ThrowAsync<InvalidParameterException>(() => _subscriberSns.SubscribeAsync(Topic, "sqs", Queue));

        // The refused request leaves the pending one as it was.
        await _topicSns.SetSubscriptionAttributesAsync(pending, "RawMessageDelivery", "true");
        _topicCloud.TryGetTopicByArn(Topic, out var topic).ShouldBeTrue();
        var token = topic.Subscriptions.Single(s => s.SubscriptionArn == pending).ConfirmationToken;
        (await _subscriberSns.ConfirmSubscriptionAsync(Topic, token)).SubscriptionArn.ShouldBe(pending);
        (await _topicSns.GetSubscriptionAttributesAsync(pending)).Attributes["PendingConfirmation"].ShouldBe("false");
    }

    /// <summary>As when a request has found the subscription just before someone else unsubscribes it.</summary>
    [Test]
    public async Task ASubscriptionDeletedMeanwhileIsNotChanged()
    {
        await CreateTopicAsync();
        await _subscriberSns.SubscribeAsync(Topic, "sqs", Queue);
        _topicCloud.TryGetTopicByArn(Topic, out var topic).ShouldBeTrue();
        var subscription = topic.Subscriptions.ShouldHaveSingleItem();
        await _topicSns.UnsubscribeAsync(subscription.SubscriptionArn);

        Should.Throw<InternalNotFoundException>(() => topic.UpdateSubscription(subscription, s => s.Raw = true));

        subscription.Raw.ShouldBeFalse();
    }

    [Test]
    public async Task AnHttpEndpointIsToldWhenSomeoneElseUnsubscribesIt()
    {
        var subscription = await SubscribeAndConfirmAsync();

        await _topicSns.UnsubscribeAsync(subscription);
        await _topicCloud.WaitForBackgroundWorkIdleAsync();

        var told = _endpoint.RequestsOfType("UnsubscribeConfirmation").ShouldHaveSingleItem();
        told.Headers["x-amz-sns-subscription-arn"].ShouldBe(subscription);
        told.Headers["x-amz-sns-topic-arn"].ShouldBe(Topic);
        await ShouldBeSignedAsync(JsonSerializer.Deserialize<JsonElement>(told.Body));
        (await _subscriberSns.ConfirmSubscriptionAsync(Topic, await TokenAsync("UnsubscribeConfirmation"))).SubscriptionArn.ShouldBe(subscription);
        (await ListAsync()).ShouldBe([subscription]);
    }

    [Test]
    public async Task UnderAuditASubscriptionThatIsNotAllowedIsServedButItsOwnerAloneStillReadsIt()
    {
        var cloud = Cloud("333333333333", IamEnforcement.Audit);
        using var sns = Sns(cloud);
        await _topicSns.CreateTopicAsync("news");

        await sns.SubscribeAsync(Topic, "sqs", "arn:aws:sqs:us-east-1:333333333333:q");

        cloud.IamAudit.Entries.ShouldHaveSingleItem().Action.ShouldBe("sns:Subscribe");
        var subscription = (await sns.ListSubscriptionsAsync()).Subscriptions.ShouldHaveSingleItem().SubscriptionArn;
        await Should.ThrowAsync<AuthorizationErrorException>(() => _topicSns.GetSubscriptionAttributesAsync(subscription));
    }

    [Test]
    public async Task ACloudOnItsOwnTakesEveryQueueForItsOwn()
    {
        var cloud = new InMemoryAwsCloud { HttpClient = _http };
        using var sns = cloud.CreateSnsClient();
        var topic = (await sns.CreateTopicAsync("news")).TopicArn;

        var subscription = (await sns.SubscribeAsync(topic, "sqs", "arn:aws:sqs:us-east-1:999999999999:q")).SubscriptionArn;

        (await sns.GetSubscriptionAttributesAsync(subscription)).Attributes["PendingConfirmation"].ShouldBe("false");
    }

    [Test]
    public async Task InACloudOnItsOwnAnUnsubscribeLinkIsTheRootUsers()
    {
        var cloud = new InMemoryAwsCloud { UsageTrackingEnabled = true };
        using var sns = cloud.CreateSnsClient();
        var topic = (await sns.CreateTopicAsync("news")).TopicArn;
        var subscription = (await sns.SubscribeAsync(topic, "sqs", "arn:aws:sqs:us-east-1:000000000000:q")).SubscriptionArn;
        using var handler = new InMemoryAwsHttpMessageHandler(cloud, AwsServiceType.Sns);
        using var browser = new HttpClient(handler, disposeHandler: false);

        using var response = await browser.GetAsync(new Uri($"https://sns.us-east-1.amazonaws.com/?Action=Unsubscribe&SubscriptionArn={subscription}"));

        response.EnsureSuccessStatusCode();
        ((await sns.ListSubscriptionsByTopicAsync(topic)).Subscriptions ?? []).ShouldBeEmpty();
    }

    [Test]
    [Arguments("true", "true")]
    [Arguments("false", "false")]
    [Arguments(null, "false")]
    public async Task ConfirmationWasAuthenticatedSaysWhetherItAskedForAuthenticateOnUnsubscribe(string? flag, string expected)
    {
        var subscription = await SubscribeAndConfirmAsync(flag);

        (await _subscriberSns.GetSubscriptionAttributesAsync(subscription)).Attributes["ConfirmationWasAuthenticated"].ShouldBe(expected);
    }

    /// <summary>A client of the account's root user. One made without credentials wouldn't sign, and so would be nobody's.</summary>
    private static AmazonSimpleNotificationServiceClient Sns(InMemoryAwsCloud cloud) => cloud.CreateSnsClient(new BasicAWSCredentials(cloud.CurrentAccountId, "any"));

    private InMemoryAwsCloud Cloud(string account, IamEnforcement enforcement = IamEnforcement.Strict) => _accounts.GetOrAdd(account, id => new InMemoryAwsCloud
    {
        CurrentAccountId = id, Accounts = _accounts, IamEnforcement = enforcement, TimeProvider = _time, HttpClient = _http,
    });

    /// <summary>Creates the topic, which the other account may subscribe to.</summary>
    private async Task CreateTopicAsync()
    {
        await _topicSns.CreateTopicAsync("news");
        await _topicSns.SetTopicAttributesAsync(Topic, "Policy",
            $$"""{"Statement":[{"Effect":"Allow","Principal":{"AWS":"{{SubscriberAccount}}"},"Action":"sns:Subscribe","Resource":"{{Topic}}"}]}""");
    }

    /// <summary>Creates the topic, subscribes the endpoint from the other account and confirms it.</summary>
    private async Task<string> SubscribeAndConfirmAsync(string? authenticateOnUnsubscribe = null)
    {
        await CreateTopicAsync();
        await _subscriberSns.SubscribeAsync(Topic, "https", Endpoint);
        return (await _subscriberSns.ConfirmSubscriptionAsync(new ConfirmSubscriptionRequest
        {
            TopicArn = Topic, Token = await TokenAsync("SubscriptionConfirmation"), AuthenticateOnUnsubscribe = authenticateOnUnsubscribe,
        })).SubscriptionArn;
    }

    private async Task<string> TokenAsync(string messageType)
    {
        await _topicCloud.WaitForBackgroundWorkIdleAsync();
        return JsonSerializer.Deserialize<JsonElement>(_endpoint.RequestsOfType(messageType).ShouldHaveSingleItem().Body).GetProperty("Token").GetString()!;
    }

    private async Task<string[]> ListAsync() =>
        [.. ((await _topicSns.ListSubscriptionsByTopicAsync(Topic)).Subscriptions ?? []).Select(s => s.SubscriptionArn)];

    private async Task ShouldBeSignedAsync(JsonElement message)
    {
        using var handler = new InMemoryAwsHttpMessageHandler(_topicCloud, AwsServiceType.Sns);
        using var http = new HttpClient(handler, disposeHandler: false);
        using var certificate = X509Certificate2.CreateFromPem(await http.GetStringAsync(new Uri(message.GetProperty("SigningCertURL").GetString()!)));
        using var key = certificate.GetRSAPublicKey()!;
        var canonical = new StringBuilder();
        foreach (var name in new[] { "Message", "MessageId", "SubscribeURL", "Timestamp", "Token", "TopicArn", "Type" })
        {
            canonical.Append(name).Append('\n').Append(message.GetProperty(name).GetString()).Append('\n');
        }

        key.VerifyData(Encoding.UTF8.GetBytes(canonical.ToString()), Convert.FromBase64String(message.GetProperty("Signature").GetString()!),
            HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1).ShouldBeTrue();
    }
}
