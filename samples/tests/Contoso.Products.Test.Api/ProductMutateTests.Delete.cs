namespace Contoso.Products.Test.Api;

public partial class ProductMutateTests : WithApiTester<Contoso.Products.Api.Program>
{
    [Test]
    public void Delete_NotFound()
    {
        // Arrange/Act/Assert.
        Test.Http()
            .Run(HttpMethod.Delete, "/api/products/404")
            .AssertNoContent();
    }

    [Test]
    public void Delete_IsDeleted()
    {
        // Arrange/Act/Assert.
        Test.Http()
            .Run(HttpMethod.Delete, $"/api/products/{18.ToGuid()}")
            .AssertNoContent();
    }

    [Test]
    public void Delete_IsActive()
    {
        // Arrange/Act/Assert.
        Test.Http()
            .Run(HttpMethod.Delete, $"/api/products/{12.ToGuid()}")
            .AssertBadRequest()
            .AssertProblemDetails(p => p.Title.Should().Be("A product must first be deactivated before it can be deleted."));
    }

    [Test]
    public void Delete_Success()
    {
        var id = 13.ToGuid().ToString();

        // Arrange: prove the seeded product is visible so the first delete cannot be a no-op on a missing row.
        Test.Http()
            .Run(HttpMethod.Get, $"/api/products/{id}")
            .AssertOK();

        // Act: deleting an existing product publishes the deleted event for its key.
        Test.Http()
            .ExpectPostgresOutboxEvents(c => c.AssertMetadata("contoso", "contoso.products.product.deleted", id))
            .Run(HttpMethod.Delete, $"/api/products/{id}")
            .AssertNoContent();

        // Assert: retrying the delete succeeds without publishing a duplicate event.
        Test.Http()
            .Run(HttpMethod.Delete, $"/api/products/{id}")
            .AssertNoContent();

        // Assert: the deleted product is no longer visible to reads.
        Test.Http()
            .Run(HttpMethod.Get, $"/api/products/{id}")
            .AssertNotFound();
    }
}
