using System.Globalization;
using System.Numerics;
using System.Text;
using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>
/// The request validation SQS performs before acting on a message or batch request, with SQS's
/// error codes and messages.
/// </summary>
internal static class SqsRequestValidation
{
    public const int MaxBatchEntries = 10;
    public const int MaxMessageAttributes = 10;
    public const int MaxDelaySeconds = 900;
    public const int MaxVisibilityTimeoutSeconds = 43_200;
    public const int MaxReceiveMessages = 10;
    public const int MaxWaitTimeSeconds = 20;
    private const int MaxFifoTokenLength = 128;
    private const int MaxAttributeNameBytes = 256;
    private const int MaxAttributeTypeBytes = 256;
    private const int MaxNumberPrecisionDigits = 38;
    private const int MaxBatchEntryIdLength = 80;

    private const string AllowedBodyCharacters = "#x9 | #xA | #xD | [#x20-#xD7FF] | [#xE000-#xFFFD] | [#x10000-#x10FFFF]";

    public static AwsServiceException Error(string code, string message) => new(message) { ErrorCode = code };

    public static AwsServiceException InvalidParameterValue(string message) => Error("InvalidParameterValue", message);

    public static AwsServiceException InvalidParameterValue(string parameter, object? value, string reason) =>
        InvalidParameterValue($"Value {value} for parameter {parameter} is invalid. Reason: {reason}");

    public static AwsServiceException MissingParameter(string parameter) =>
        Error("MissingParameter", $"The request must contain the parameter {parameter}.");

    /// <summary>
    /// The checks every batch request gets before any entry is processed: at least one and at most
    /// ten entries, each with a well-formed Id that no other entry repeats.
    /// </summary>
    /// <param name="entryType">The entry type SQS names in the empty-batch message, e.g. <c>SendMessageBatchRequestEntry</c>.</param>
    public static void ValidateBatchRequest<TEntry>(List<TEntry>? entries, Func<TEntry, string?> getId, string entryType)
    {
        if (entries is not { Count: > 0 })
        {
            throw Error("EmptyBatchRequest", $"There should be at least one {entryType} in the request.");
        }

        if (entries.Count > MaxBatchEntries)
        {
            throw Error("TooManyEntriesInBatchRequest",
                $"Maximum number of entries per request are {MaxBatchEntries}. You have sent {entries.Count}.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var id = getId(entry);
            if (string.IsNullOrEmpty(id) || id!.Length > MaxBatchEntryIdLength || !IsBatchEntryId(id))
            {
                throw Error("InvalidBatchEntryId",
                    "A batch entry id can only contain alphanumeric characters, hyphens and underscores. It can be at most 80 letters long.");
            }

            if (!seen.Add(id))
            {
                throw Error("BatchEntryIdsNotDistinct", $"Id {id} repeated.");
            }
        }
    }

    private static bool IsBatchEntryId(string id)
    {
        foreach (var c in id)
        {
            if (!(IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Bounds on the parameters of a <c>ReceiveMessage</c> call. <c>ReceiveRequestAttemptId</c> applies
    /// only to FIFO queues: a standard queue ignores it, so leaves it unchecked.
    /// </summary>
    public static void ValidateReceive(ReceiveMessageRequest request, bool isFifo)
    {
        if (request.MaxNumberOfMessages is { } max and (< 1 or > MaxReceiveMessages))
        {
            throw InvalidParameterValue("MaxNumberOfMessages", max, $"Must be between 1 and {MaxReceiveMessages}, if provided.");
        }

        if (request.WaitTimeSeconds is { } wait and (< 0 or > MaxWaitTimeSeconds))
        {
            throw InvalidParameterValue("WaitTimeSeconds", wait, $"Must be >= 0 and <= {MaxWaitTimeSeconds}, if provided.");
        }

        if (request.VisibilityTimeout is { } visibility)
        {
            ValidateVisibilityTimeout(visibility);
        }

        if (isFifo && request.ReceiveRequestAttemptId is { } attemptId)
        {
            ValidateFifoToken("ReceiveRequestAttemptId", attemptId);
        }
    }

    public static void ValidateVisibilityTimeout(int visibilityTimeout)
    {
        if (visibilityTimeout is < 0 or > MaxVisibilityTimeoutSeconds)
        {
            throw InvalidParameterValue("VisibilityTimeout", visibilityTimeout,
                $"VisibilityTimeout must be an integer between 0 and {MaxVisibilityTimeoutSeconds}.");
        }
    }

    /// <summary>The refusal of a visibility change that would keep a message in flight past 12 hours from when it was received.</summary>
    public static AwsServiceException VisibilityCapExceeded(int visibilityTimeout) =>
        InvalidParameterValue("VisibilityTimeout", visibilityTimeout,
            $"Total VisibilityTimeout for the message is beyond the limit [{MaxVisibilityTimeoutSeconds} seconds].");

    /// <summary>What a send names, single or batched, for <see cref="ValidateSend"/>.</summary>
    public readonly record struct SendParameters(
        string? MessageBody,
        int? DelaySeconds,
        string? MessageGroupId,
        string? MessageDeduplicationId,
        Dictionary<string, MessageAttributeValue>? MessageAttributes,
        Dictionary<string, MessageSystemAttributeValue>? MessageSystemAttributes);

    /// <summary>
    /// Validates one message for <paramref name="queue"/>, as <c>SendMessage</c> does, or as the
    /// entry at zero-based <paramref name="batchIndex"/> of a <c>SendMessageBatch</c>.
    /// </summary>
    /// <returns>The error to report, or <see langword="null"/> when the message is valid.</returns>
    public static AwsServiceException? ValidateSend(SqsQueueResource queue, in SendParameters send, int? batchIndex = null)
    {
        if (string.IsNullOrEmpty(send.MessageBody))
        {
            return batchIndex is { } index
                ? Error("EmptyValue", $"No Value Found for SendMessageBatchRequestEntry.{index + 1}.MessageBody.")
                : MissingParameter("MessageBody");
        }

        if (send.DelaySeconds is { } delay)
        {
            if (delay is < 0 or > MaxDelaySeconds)
            {
                return InvalidParameterValue("DelaySeconds", delay, $"DelaySeconds must be >= 0 and <= {MaxDelaySeconds}.");
            }

            if (queue.IsFifo && delay != 0)
            {
                return NotValidForQueueType("DelaySeconds", delay);
            }
        }

        // A FIFO queue takes an empty MessageGroupId for an absent one.
        if (queue.IsFifo && send.MessageGroupId is "")
        {
            return MissingParameter("MessageGroupId");
        }

        // A batch entry (whose refusal refuses a FIFO queue's whole batch) reports a group or deduplication id
        // refusal as the bare reason, without the "Value ... Reason:" wrapper or the final period.
        var bareEntryReason = batchIndex is not null;

        if (send.MessageGroupId is { } groupId)
        {
            if (ValidateFifoTokenOrNull("MessageGroupId", groupId) is { } groupError)
            {
                return bareEntryReason ? InvalidParameterValue(FifoTokenReason("MessageGroupId")) : groupError;
            }
        }
        else if (queue.IsFifo)
        {
            return MissingParameter("MessageGroupId");
        }

        if (send.MessageDeduplicationId is { } deduplicationId)
        {
            if (!queue.IsFifo)
            {
                return bareEntryReason
                    ? InvalidParameterValue(NotValidForQueueTypeReason)
                    : NotValidForQueueType("MessageDeduplicationId", deduplicationId);
            }

            if (ValidateFifoTokenOrNull("MessageDeduplicationId", deduplicationId) is { } deduplicationError)
            {
                return bareEntryReason ? InvalidParameterValue(FifoTokenReason("MessageDeduplicationId")) : deduplicationError;
            }
        }
        else if (queue.IsFifo && !queue.ContentBasedDeduplication)
        {
            return InvalidParameterValue(
                "The queue should either have ContentBasedDeduplication enabled or MessageDeduplicationId provided explicitly");
        }

        if (ValidateMessageAttributes(send.MessageAttributes) is { } attributeError)
        {
            return attributeError;
        }

        if (ValidateSystemAttributes(send.MessageSystemAttributes) is { } systemAttributeError)
        {
            return systemAttributeError;
        }

        if (FindInvalidBodyCharacter(send.MessageBody!) is { } invalidCharacter)
        {
            return Error("InvalidMessageContents",
                $"Invalid binary character '#x{invalidCharacter:X}' was found in the message body, the set of allowed characters is {AllowedBodyCharacters}.");
        }

        var size = MessageSize(send.MessageBody!, send.MessageAttributes);
        if (size > queue.MaximumMessageSize)
        {
            var verb = batchIndex is null ? "are invalid" : "cannot be validated";
            return InvalidParameterValue(
                $"One or more parameters {verb}. Reason: Message must be shorter than {queue.MaximumMessageSize} bytes.");
        }

        return null;
    }

    /// <summary>
    /// Refuses a request whose message carries a list-valued attribute, which SQS reserves but does not
    /// support, before anything of the request is acted on.
    /// </summary>
    /// <param name="operation"><c>SendMessage</c>, or <c>SendMessageBatch</c>, where one such entry refuses the whole request.</param>
    public static void RefuseListValues(Dictionary<string, MessageAttributeValue>? attributes,
        Dictionary<string, MessageSystemAttributeValue>? systemAttributes, string operation)
    {
        if (attributes?.Values.Any(value => value.StringListValues is { Count: > 0 } || value.BinaryListValues is { Count: > 0 }) == true
            || systemAttributes?.Values.Any(value => value.StringListValues is { Count: > 0 } || value.BinaryListValues is { Count: > 0 }) == true)
        {
            throw Error("AWS.SimpleQueueService.UnsupportedOperation",
                $"Message attribute list values in {operation} operation are not supported.");
        }
    }

    private const string NotValidForQueueTypeReason = "The request include parameter that is not valid for this queue type";

    private static AwsServiceException NotValidForQueueType(string parameter, object value) =>
        InvalidParameterValue(parameter, value, NotValidForQueueTypeReason + ".");

    private static string FifoTokenReason(string parameter) =>
        $"{parameter} can only include alphanumeric and punctuation characters. 1 to {MaxFifoTokenLength} in length";

    /// <summary>
    /// The size SQS counts against <c>MaximumMessageSize</c>: the body's UTF-8 bytes plus each
    /// attribute's name, data type and value. System attributes are not counted.
    /// </summary>
    public static int MessageSize(string messageBody, Dictionary<string, MessageAttributeValue>? messageAttributes)
    {
        var totalSize = Encoding.UTF8.GetByteCount(messageBody);
        foreach (var (name, value) in messageAttributes ?? [])
        {
            totalSize += Encoding.UTF8.GetByteCount(name);
            totalSize += Encoding.UTF8.GetByteCount(value.DataType ?? string.Empty);
            if (value.BinaryValue is not null)
            {
                totalSize += (int)value.BinaryValue.Length;
            }
            else if (value.StringValue is not null)
            {
                totalSize += Encoding.UTF8.GetByteCount(value.StringValue);
            }
        }

        return totalSize;
    }

    public static void ValidateFifoToken(string parameter, string value)
    {
        if (ValidateFifoTokenOrNull(parameter, value) is { } error)
        {
            throw error;
        }
    }

    /// <summary>MessageGroupId, MessageDeduplicationId and ReceiveRequestAttemptId: 1 to 128 printable ASCII characters.</summary>
    private static AwsServiceException? ValidateFifoTokenOrNull(string parameter, string value)
    {
        var valid = value.Length is > 0 and <= MaxFifoTokenLength;
        foreach (var c in value)
        {
            valid &= c is >= '!' and <= '~';
        }

        return valid
            ? null
            : InvalidParameterValue(parameter, value, FifoTokenReason(parameter) + ".");
    }

    /// <summary>The first character outside the XML 1.0 character set SQS allows in a body or an attribute's type or string value, if any.</summary>
    private static int? FindInvalidBodyCharacter(string body)
    {
        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];
            if (char.IsHighSurrogate(c) && i + 1 < body.Length && char.IsLowSurrogate(body[i + 1]))
            {
                // Every supplementary-plane code point (#x10000-#x10FFFF) is allowed.
                i++;
                continue;
            }

            if (!(c is '\t' or '\n' or '\r' or (>= '\x20' and <= '퟿') or (>= '' and <= '�')))
            {
                return c;
            }
        }

        return null;
    }

    private static AwsServiceException? ValidateMessageAttributes(Dictionary<string, MessageAttributeValue>? attributes)
    {
        if (attributes is null)
        {
            return null;
        }

        if (attributes.Count > MaxMessageAttributes)
        {
            return InvalidParameterValue(
                $"Number of message attributes [{attributes.Count}] exceeds the allowed maximum [{MaxMessageAttributes}].");
        }

        foreach (var (name, value) in attributes)
        {
            if ((ValidateAttributeName(name) ?? ValidateAttributeValue(name, value)) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    private static AwsServiceException? ValidateAttributeName(string name)
    {
        if (name.Length == 0)
        {
            return InvalidParameterValue("The request must contain non-empty message (user) attribute names.");
        }

        if (Encoding.UTF8.GetByteCount(name) > MaxAttributeNameBytes)
        {
            return InvalidParameterValue($"Message (user) attribute name must be shorter than {MaxAttributeNameBytes} bytes.");
        }

        if (name.StartsWith("AWS.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Amazon.", StringComparison.OrdinalIgnoreCase))
        {
            return InvalidParameterValue(
                "You can't use message attribute names beginning with 'AWS.' or 'Amazon'. These strings are reserved for internal use.");
        }

        if (name.StartsWith('.'))
        {
            return InvalidParameterValue("Message (user) attribute name must not begin with character '.'.");
        }

        if (name.EndsWith('.'))
        {
            return InvalidParameterValue("Message (user) attribute name must not end with character '.'.");
        }

        if (name.Contains("..", StringComparison.Ordinal))
        {
            return InvalidParameterValue("Message (user) attribute name must not have successive '.' characters.");
        }

        foreach (var c in name)
        {
            if (!(IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                return InvalidParameterValue(
                    $"Message (user) attribute name contains invalid non-alphanumeric character '#x{(int)c:X}'. You can use only alphanumeric characters, hyphens (-), underscores (_), or periods (.).");
            }
        }

        return null;
    }

    private static AwsServiceException? ValidateAttributeValue(string name, MessageAttributeValue value)
    {
        if (value.DataType is not { Length: > 0 } dataType)
        {
            return InvalidParameterValue($"Message (user) attribute '{name}' must contain a non-empty attribute type.");
        }

        if (Encoding.UTF8.GetByteCount(dataType) > MaxAttributeTypeBytes)
        {
            return InvalidParameterValue($"Message (user) attribute type must be shorter than {MaxAttributeTypeBytes} bytes.");
        }

        if (FindInvalidBodyCharacter(dataType) is { } invalidTypeCharacter)
        {
            return InvalidParameterValue(
                $"Message (user) attribute '{name}' type contains invalid binary character '#x{invalidTypeCharacter:X}'. You must use only the following sets of supported characters: {AllowedBodyCharacters}.");
        }

        // A data type is String, Number or Binary, optionally followed by '.' and a non-empty custom label.
        var dot = dataType.IndexOf('.', StringComparison.Ordinal);
        var baseType = dot < 0 ? dataType : dataType[..dot];
        if (baseType is not ("String" or "Number" or "Binary") || dot == dataType.Length - 1)
        {
            return InvalidParameterValue(
                $"The type of message (user) attribute '{name}' is invalid. You must use only the following supported type prefixes: Binary, Number, String.");
        }

        var isBinary = baseType == "Binary";
        var field = isBinary ? "Binary" : "String";
        var hasString = value.StringValue is not null;
        var hasBinary = value.BinaryValue is not null;
        if (value is { StringValue.Length: > 0, BinaryValue.Length: > 0 })
        {
            return InvalidParameterValue($"Message (user) attribute '{name}' must have a single value.");
        }

        if (isBinary ? hasString && !hasBinary : hasBinary && !hasString)
        {
            return InvalidParameterValue($"Message (user) attribute '{name}' with type '{baseType}' must use field '{field}'.");
        }

        if (isBinary ? value.BinaryValue is not { Length: > 0 } : string.IsNullOrEmpty(value.StringValue))
        {
            // The type is named whole here, custom label included, though the wrong-field message above names only its base type.
            return InvalidParameterValue($"Message (user) attribute '{name}' must contain a non-empty value of type '{dataType}'.");
        }

        if (!isBinary && FindInvalidBodyCharacter(value.StringValue!) is { } invalidValueCharacter)
        {
            return InvalidParameterValue(
                $"Message (user) attribute '{name}' value contains invalid binary character '#x{invalidValueCharacter:X}'. You must use only the following supported characters: {AllowedBodyCharacters}.");
        }

        if (baseType == "Number")
        {
            var number = value.StringValue!;
            if (!IsNumber(number))
            {
                return InvalidParameterValue($"Can't cast the value of message (user) attribute '{name}' to a number.");
            }

            if (PrecisionDigits(number) > MaxNumberPrecisionDigits)
            {
                return InvalidParameterValue(
                    $"Message (user) attribute '{name}' number value [{number}] must contain fewer than {MaxNumberPrecisionDigits} precision digits.");
            }

            if (!IsInNumberRange(number))
            {
                return InvalidParameterValue(
                    $"Message (user) attribute '{name}' number value [{number}] must be between 10^-128 and 10^126.");
            }
        }

        return null;
    }

    /// <summary>The significant digits of a number in <see cref="IsNumber"/> form.</summary>
    private static int PrecisionDigits(string number)
    {
        var exponent = number.IndexOfAny(['e', 'E']);
        var mantissa = exponent < 0 ? number : number[..exponent];
        var digits = mantissa.TrimStart('+', '-').Replace(".", string.Empty, StringComparison.Ordinal).TrimStart('0');
        return Math.Max(digits.Length, 1);
    }

    /// <summary>
    /// A Number attribute as SQS stores it, in canonical form: no sign on zero or a positive
    /// number, no leading or trailing zeros, and exponent notation written out in plain notation
    /// (<c>007.500</c> reads back as <c>7.5</c>, <c>1.50e1</c> as <c>15</c>, <c>-0</c> as <c>0</c>), as Java's
    /// <c>BigDecimal.stripTrailingZeros().toPlainString()</c> writes it.
    /// </summary>
    /// <remarks>
    /// A value whose plain form would be longer than <see cref="MaxPlainNumberLength"/> characters is
    /// kept as sent; validation refuses any number that long.
    /// </remarks>
    public static string NormalizeNumber(string number)
    {
        var (negative, digits, exponent) = ParseNumber(number);
        if (digits.Length == 0)
        {
            return "0";
        }

        var plainLength = exponent >= 0 ? digits.Length + exponent : BigInteger.Max(digits.Length, -exponent + 1) + 1;
        if (plainLength > MaxPlainNumberLength)
        {
            return number;
        }

        string plain;
        if (exponent >= 0)
        {
            plain = digits + new string('0', (int)exponent);
        }
        else
        {
            var scale = (int)-exponent;
            var padded = digits.PadLeft(scale + 1, '0');
            plain = padded[..^scale] + "." + padded[^scale..];
        }

        return negative ? "-" + plain : plain;
    }

    /// <summary>Whether a number in <see cref="IsNumber"/> form is zero or has a magnitude in [10^-128, 10^126).</summary>
    private static bool IsInNumberRange(string number)
    {
        var (_, digits, exponent) = ParseNumber(number);
        if (digits.Length == 0)
        {
            return true;
        }

        var magnitude = digits.Length - 1 + exponent;
        return magnitude >= -128 && magnitude <= 125;
    }

    /// <summary>
    /// A number in <see cref="IsNumber"/> form as its sign, its significant digits (no leading or
    /// trailing zeros; empty for zero) and the power of ten of the last of them.
    /// </summary>
    private static (bool Negative, string Digits, BigInteger Exponent) ParseNumber(string number)
    {
        var exponentAt = number.IndexOfAny(['e', 'E']);
        var exponent = exponentAt < 0
            ? BigInteger.Zero
            : BigInteger.Parse(number[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = exponentAt < 0 ? number : number[..exponentAt];
        var negative = mantissa.Length > 0 && mantissa[0] == '-';
        mantissa = mantissa.TrimStart('+', '-');
        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var fractionDigits = point < 0 ? 0 : mantissa.Length - point - 1;
        var digits = mantissa.Replace(".", string.Empty, StringComparison.Ordinal).TrimStart('0');
        var significant = digits.TrimEnd('0');
        return (negative, significant, exponent + (digits.Length - significant.Length) - fractionDigits);
    }

    /// <summary>The longest plain-notation Number <see cref="NormalizeNumber"/> writes out.</summary>
    private const int MaxPlainNumberLength = 256;

    private static AwsServiceException? ValidateSystemAttributes(Dictionary<string, MessageSystemAttributeValue>? attributes)
    {
        foreach (var (name, value) in attributes ?? [])
        {
            if (!string.Equals(name, InternalMessageSystemAttributeName.AWSTraceHeader, StringComparison.Ordinal))
            {
                return InvalidParameterValue($"Message system attribute name '{name}' is invalid.");
            }

            if (value is { StringValue.Length: > 0, BinaryValue.Length: > 0 })
            {
                return InvalidParameterValue($"Message system attribute '{name}' must have a single value.");
            }

            if (value.DataType is null or "String" && string.IsNullOrEmpty(value.StringValue))
            {
                return InvalidParameterValue(
                    $"Message system attribute '{name}' must contain a non-empty value of type 'String'.");
            }

            if (value.DataType is null or "String" && FindInvalidBodyCharacter(value.StringValue!) is { } invalid)
            {
                return InvalidParameterValue(
                    $"Message system attribute '{name}' value contains invalid binary character '#x{invalid:X}'. " +
                    $"You must use only the following supported characters: {AllowedBodyCharacters}.");
            }

            if (value.DataType?.StartsWith("Binary", StringComparison.Ordinal) == true && value.BinaryValue is not { Length: > 0 })
            {
                return InvalidParameterValue(
                    $"Message system attribute '{name}' must contain a non-empty value of type '{value.DataType}'.");
            }
        }

        return null;
    }

    /// <summary>
    /// Whether an <c>AWSTraceHeader</c> is kept on the message. SQS accepts but silently drops a
    /// header that is not a String or does not parse as an X-Ray trace header.
    /// </summary>
    public static bool IsWellFormedTraceHeader(MessageSystemAttributeValue value)
    {
        return value.DataType is null or "String" && value.StringValue is not null && IsWellFormedTraceHeader(value.StringValue);
    }

    /// <summary>Whether <paramref name="header"/> parses as an X-Ray trace header: it has a well-formed <c>Root=</c>.</summary>
    public static bool IsWellFormedTraceHeader(string header)
    {
        foreach (var part in header.Split(';'))
        {
            if (part.StartsWith("Root=", StringComparison.Ordinal))
            {
                return IsTraceRoot(part["Root=".Length..]);
            }
        }

        return false;
    }

    private static bool IsAsciiLetterOrDigit(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9');

    /// <summary>A decimal number, optionally signed and in exponent notation, with no surrounding whitespace.</summary>
    private static bool IsNumber(string value)
    {
        var i = 0;
        if (i < value.Length && value[i] is '+' or '-')
        {
            i++;
        }

        var digits = CountDigits(value, ref i);
        if (i < value.Length && value[i] == '.')
        {
            i++;
            digits += CountDigits(value, ref i);
        }

        if (digits == 0)
        {
            return false;
        }

        if (i < value.Length && value[i] is 'e' or 'E')
        {
            i++;
            if (i < value.Length && value[i] is '+' or '-')
            {
                i++;
            }

            if (CountDigits(value, ref i) == 0)
            {
                return false;
            }
        }

        return i == value.Length;
    }

    private static int CountDigits(string value, ref int index)
    {
        var start = index;
        while (index < value.Length && value[index] is >= '0' and <= '9')
        {
            index++;
        }

        return index - start;
    }

    /// <summary>An X-Ray trace id: <c>1-</c>, 8 hex digits, <c>-</c>, 24 hex digits.</summary>
    private static bool IsTraceRoot(string root)
    {
        if (root.Length != 35 || !root.StartsWith("1-", StringComparison.Ordinal) || root[10] != '-')
        {
            return false;
        }

        for (var i = 2; i < root.Length; i++)
        {
            if (i != 10 && !Uri.IsHexDigit(root[i]))
            {
                return false;
            }
        }

        return true;
    }
}
