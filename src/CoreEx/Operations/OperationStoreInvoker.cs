namespace CoreEx.Operations;

/// <summary>
/// Provides the <see cref="OperationStoreBase"/> invoker.
/// </summary>
[InvokerName("CoreEx.Operations.OperationStore")]
public sealed class OperationStoreInvoker : InvokerBase<OperationStoreBase>
{
    private static OperationStoreInvoker? _default;

    /// <summary>
    /// Gets the default <see cref="OperationStoreInvoker"/> instance.
    /// </summary>
    public static OperationStoreInvoker Default => ExecutionContext.GetService<OperationStoreInvoker>() ?? (_default ??= new OperationStoreInvoker());
}
