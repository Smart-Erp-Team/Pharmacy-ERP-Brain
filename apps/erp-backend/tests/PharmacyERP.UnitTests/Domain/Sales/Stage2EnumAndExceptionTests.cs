namespace PharmacyERP.UnitTests.Domain.Sales;

/// <summary>
/// High-signal invariant tests verifying exact case-sensitive wire/DB enum names, integer values,
/// Stage 1 <see cref="ErrorCode"/> backward compatibility, and Stage 2 domain exception hierarchies.
/// </summary>
public sealed class Stage2EnumAndExceptionTests
{
    [Fact]
    public void OrderChannel_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<OrderChannel>(
            ("POS", 1));
    }

    [Fact]
    public void SalesOrderStatus_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SalesOrderStatus>(
            ("DRAFT", 1),
            ("COMPLETED", 2),
            ("CANCELLED", 3));
    }

    [Fact]
    public void SalesInvoiceStatus_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SalesInvoiceStatus>(
            ("ISSUED", 1));
    }

    [Fact]
    public void SalesPaymentStatus_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SalesPaymentStatus>(
            ("PAID", 1),
            ("PARTIALLY_REFUNDED", 2),
            ("REFUNDED", 3));
    }

    [Fact]
    public void PaymentMethod_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<PaymentMethod>(
            ("CASH", 1));
    }

    [Fact]
    public void SalesReturnStatus_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SalesReturnStatus>(
            ("DRAFT", 1),
            ("POSTED", 2),
            ("CANCELLED", 3));
    }

    [Fact]
    public void SalesRefundStatus_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SalesRefundStatus>(
            ("NOT_REFUNDED", 1),
            ("PARTIALLY_REFUNDED", 2),
            ("REFUNDED", 3));
    }

    [Fact]
    public void ReturnDisposition_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<ReturnDisposition>(
            ("RESTOCK", 1),
            ("QUARANTINE", 2),
            ("SCRAP", 3));
    }

    [Fact]
    public void SyncOperationType_HasExactClosedBlueprintCheckSetAndValues()
    {
        AssertEnumContract<SyncOperationType>(
            ("COMPLETE_SALES_ORDER", 1),
            ("POST_SALES_RETURN", 2),
            ("POST_INVENTORY_ADJUSTMENT", 3),
            ("RECEIVE_PURCHASE_ORDER", 4),
            ("CANCEL_REMAINING_PURCHASE_ORDER", 5),
            ("POST_VENDOR_RETURN", 6),
            ("SETTLE_SALES_RETURN_REFUND", 7));
    }

    [Fact]
    public void SyncProcessingStatus_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SyncProcessingStatus>(
            ("RECEIVED", 1),
            ("APPLIED", 2),
            ("CONFLICT", 3),
            ("FAILED", 4),
            ("DISCARDED", 5),
            ("PARKED", 6));
    }

    [Fact]
    public void SyncResultCode_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SyncResultCode>(
            ("APPLIED", 1),
            ("CONFLICT", 2),
            ("FAILED", 3));
    }

    [Fact]
    public void SyncDeliveryOutcome_HasExactBlueprintNamesAndValues()
    {
        AssertEnumContract<SyncDeliveryOutcome>(
            ("APPLIED", 1),
            ("ALREADY_APPLIED", 2),
            ("CONFLICT", 3),
            ("FAILED", 4),
            ("DISCARDED", 5),
            ("PARKED", 6));
    }

    [Fact]
    public void ErrorCode_PreservesAllStage1ValuesInOrder_AndAppendsSyncCursorExpired()
    {
        var expectedNames = new[]
        {
            "MALFORMED_REQUEST",
            "UNAUTHORIZED",
            "FORBIDDEN",
            "FORBIDDEN_BRANCH",
            "NOT_FOUND",
            "CONFLICT",
            "INVALID_STATE_TRANSITION",
            "OUT_OF_STOCK",
            "IDEMPOTENCY_MISMATCH",
            "VALIDATION_ERROR",
            "EXPIRY_POLICY_VIOLATION",
            "SYNC_CURSOR_EXPIRED"
        };

        var actualNames = Enum.GetNames<ErrorCode>();

        Assert.Equal(12, actualNames.Length);
        Assert.Equal(expectedNames, actualNames);
        Assert.Equal(11, (int)ErrorCode.SYNC_CURSOR_EXPIRED);
    }

    [Fact]
    public void SalesDomainException_InheritsFromDomainException_AndPreservesMessageAndInnerException()
    {
        const string message = "Sales invariant violated.";
        var innerException = new InvalidOperationException("Root cause");

        var simpleException = new SalesDomainException(message);
        var wrappedException = new SalesDomainException(message, innerException);

        Assert.IsAssignableFrom<DomainException>(simpleException);
        Assert.Equal(message, simpleException.Message);
        Assert.Null(simpleException.InnerException);

        Assert.IsAssignableFrom<DomainException>(wrappedException);
        Assert.Equal(message, wrappedException.Message);
        Assert.Same(innerException, wrappedException.InnerException);
    }

    [Fact]
    public void SyncDomainException_InheritsFromDomainException_AndPreservesMessageAndInnerException()
    {
        const string message = "Sync invariant violated.";
        var innerException = new InvalidOperationException("Root cause");

        var simpleException = new SyncDomainException(message);
        var wrappedException = new SyncDomainException(message, innerException);

        Assert.IsAssignableFrom<DomainException>(simpleException);
        Assert.Equal(message, simpleException.Message);
        Assert.Null(simpleException.InnerException);

        Assert.IsAssignableFrom<DomainException>(wrappedException);
        Assert.Equal(message, wrappedException.Message);
        Assert.Same(innerException, wrappedException.InnerException);
    }

    public static TheoryData<SalesDomainException, Func<string, SalesDomainException>> AllSalesSubclasses => new()
    {
        { new InvalidSalesOrderStateTransitionException(), custom => new InvalidSalesOrderStateTransitionException(custom) },
        { new ImmutableSalesInvoiceException(), custom => new ImmutableSalesInvoiceException(custom) },
        { new InvalidSalesPaymentAmountException(), custom => new InvalidSalesPaymentAmountException(custom) },
        { new InvalidSalesRefundAmountException(), custom => new InvalidSalesRefundAmountException(custom) }
    };

    [Theory]
    [MemberData(nameof(AllSalesSubclasses))]
    public void SalesDomainExceptionSubclasses_AreSealed_InheritProperly_AndSupportDefaultAndCustomMessages(
        SalesDomainException defaultInstance,
        Func<string, SalesDomainException> customFactory)
    {
        var exceptionType = defaultInstance.GetType();
        const string customMessage = "Custom sales domain violation.";

        Assert.True(exceptionType.IsSealed, $"{exceptionType.Name} must be sealed.");
        Assert.IsAssignableFrom<SalesDomainException>(defaultInstance);
        Assert.IsAssignableFrom<DomainException>(defaultInstance);
        Assert.False(string.IsNullOrWhiteSpace(defaultInstance.Message));

        var customInstance = customFactory(customMessage);
        Assert.Equal(customMessage, customInstance.Message);
    }

    public static TheoryData<SyncDomainException, Func<string, SyncDomainException>> AllSyncSubclasses => new()
    {
        { new ImmutableSyncResultCodeException(), custom => new ImmutableSyncResultCodeException(custom) },
        { new InvalidSyncSequenceException(), custom => new InvalidSyncSequenceException(custom) }
    };

    [Theory]
    [MemberData(nameof(AllSyncSubclasses))]
    public void SyncDomainExceptionSubclasses_AreSealed_InheritProperly_AndSupportDefaultAndCustomMessages(
        SyncDomainException defaultInstance,
        Func<string, SyncDomainException> customFactory)
    {
        var exceptionType = defaultInstance.GetType();
        const string customMessage = "Custom sync domain violation.";

        Assert.True(exceptionType.IsSealed, $"{exceptionType.Name} must be sealed.");
        Assert.IsAssignableFrom<SyncDomainException>(defaultInstance);
        Assert.IsAssignableFrom<DomainException>(defaultInstance);
        Assert.False(string.IsNullOrWhiteSpace(defaultInstance.Message));

        var customInstance = customFactory(customMessage);
        Assert.Equal(customMessage, customInstance.Message);
    }

    private static void AssertEnumContract<TEnum>(params (string Name, int Value)[] expectedMembers)
        where TEnum : struct, Enum
    {
        var actualNames = Enum.GetNames<TEnum>();
        var actualValues = Enum.GetValues<TEnum>();

        Assert.Equal(expectedMembers.Length, actualNames.Length);
        Assert.Equal(expectedMembers.Length, actualValues.Length);
        Assert.Equal(expectedMembers.Select(member => member.Name).ToArray(), actualNames);

        for (var index = 0; index < expectedMembers.Length; index++)
        {
            var expected = expectedMembers[index];
            var actual = actualValues[index];

            Assert.Equal(expected.Name, actual.ToString());
            Assert.Equal(expected.Value, Convert.ToInt32(actual));
        }
    }
}
