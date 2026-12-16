namespace Contoso.Orders.Infrastructure.Repositories;

public partial class ReferenceDataRepository(OrdersEfDb ef)
{
    private readonly OrdersEfDb _ef = ef.ThrowIfNull();
}
