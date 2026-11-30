using System.Net;
using System.Net.Http.Json;
using AdminPlatform.Common.Pagination;
using AdminPlatform.Modules.Catalog.Application.Categories;
using AdminPlatform.Modules.Catalog.Application.ModifierGroups;
using AdminPlatform.Modules.Catalog.Application.Products;
using AdminPlatform.Modules.Catalog.Application.PublicCatalog;
using AdminPlatform.Modules.Catalog.Application.SalesMenuProducts;
using AdminPlatform.Modules.Catalog.Application.SalesMenus;

namespace AdminPlatform.IntegrationTests;

[Collection("Api")]
public class CatalogCrudTests
{
    private readonly AdminPlatformApiFactory _factory;

    public CatalogCrudTests(AdminPlatformApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Catalog_can_be_built_edited_and_published_to_the_public_snapshot()
    {
        using var client = await AuthTestHelper.CreateAdminClientAsync(_factory);
        var suffix = Guid.NewGuid().ToString("n")[..8];

        var group = await CreateAsync<CategoryResponse>(client, "/api/v1/catalog/categories", new CreateCategoryRequest($"Món ăn {suffix}", null, 1, true));
        var leaf = await CreateAsync<CategoryResponse>(client, "/api/v1/catalog/categories", new CreateCategoryRequest($"Bánh cuốn {suffix}", group.Id, 1, true));

        var modifierGroup = await CreateAsync<ModifierGroupResponse>(client, "/api/v1/catalog/modifier-groups", new CreateModifierGroupRequest(
            "Nước mắm", "single", true, [new(null, "Cay", 0, true), new(null, "Không cay", 0, false)]));
        Assert.Equal("single", modifierGroup.SelectionType);

        var product = await CreateAsync<ProductResponse>(client, "/api/v1/catalog/products", new CreateProductRequest(
            $"Bánh cuốn thịt {suffix}", null, leaf.Id, 56000, 60000, "Nhân thịt", "<p>Bánh cuốn <strong>nhân thịt</strong></p><script>alert(1)</script>", true, "DISH", 4.8m, 25,
            ["media-banh-cuon-dish"], [modifierGroup.Id]));
        Assert.Equal($"banh-cuon-thit-{suffix}", product.Slug);
        Assert.Equal(["media-banh-cuon-dish"], product.MediaIds);

        var menu = await CreateAsync<SalesMenuResponse>(client, "/api/v1/catalog/sales-menus", new CreateSalesMenuRequest($"menu-{suffix}", "Thực đơn test", true));
        var placement = await CreateAsync<SalesMenuProductResponse>(client, "/api/v1/catalog/sales-menu-products",
            new CreateSalesMenuProductRequest(menu.Id, product.Id, 50000, 1, true));

        // Duplicate placement and duplicate menu code are conflicts.
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/v1/catalog/sales-menu-products",
            new CreateSalesMenuProductRequest(menu.Id, product.Id, null, 2, true))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/v1/catalog/sales-menus",
            new CreateSalesMenuRequest($"menu-{suffix}", "Trùng", true))).StatusCode);

        // Editing options keeps the id of an option that is sent back.
        var keptOptionId = modifierGroup.Options[0].Id;
        var updatedGroup = await (await client.PutAsJsonAsync($"/api/v1/catalog/modifier-groups/{modifierGroup.Id}", new UpdateModifierGroupRequest(
            "Nước mắm", "single", true, [new(keptOptionId, "Cay vừa", 0, true), new(null, "Thêm nước mắm", 5000, false)])))
            .Content.ReadFromJsonAsync<ModifierGroupResponse>();
        Assert.Equal(keptOptionId, updatedGroup!.Options[0].Id);
        Assert.Equal(2, updatedGroup.Options.Count);

        using var anonymous = _factory.CreateClient();
        var snapshot = (await anonymous.GetFromJsonAsync<PublicCatalogResponse>("/api/v1/catalog/public"))!;
        Assert.Contains(snapshot.SalesMenus, m => m.Code == $"menu-{suffix}");
        Assert.Contains(snapshot.SalesMenuProducts, mp => mp.Id == placement.Id && mp.PriceOverride == 50000);
        var publicProduct = Assert.Single(snapshot.Products, p => p.Id == product.Id);
        Assert.Equal([modifierGroup.Id], publicProduct.ModifierGroupIds);

        // Deactivating the product hides it and its placement from the public snapshot.
        var update = new UpdateProductRequest(product.Name, null, leaf.Id, 56000, null, null, null, false, null, null, null, [], [modifierGroup.Id]);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/catalog/products/{product.Id}", update)).StatusCode);
        snapshot = (await anonymous.GetFromJsonAsync<PublicCatalogResponse>("/api/v1/catalog/public"))!;
        Assert.DoesNotContain(snapshot.Products, p => p.Id == product.Id);
        Assert.DoesNotContain(snapshot.SalesMenuProducts, mp => mp.Id == placement.Id);

        // Deleting a category is never blocked: sub-categories move up one level, products become uncategorized.
        var groupImpact = (await client.GetFromJsonAsync<CategoryDeleteImpactResponse>($"/api/v1/catalog/categories/{group.Id}/delete-impact"))!;
        Assert.Equal(1, groupImpact.ChildCount);
        Assert.Equal(0, groupImpact.ProductCount);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/catalog/categories/{group.Id}")).StatusCode);
        var movedLeaf = (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/catalog/categories/{leaf.Id}"))!;
        Assert.Null(movedLeaf.ParentId);

        var leafImpact = (await client.GetFromJsonAsync<CategoryDeleteImpactResponse>($"/api/v1/catalog/categories/{leaf.Id}/delete-impact"))!;
        Assert.Equal(1, leafImpact.ProductCount);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/catalog/categories/{leaf.Id}")).StatusCode);
        var orphan = (await client.GetFromJsonAsync<ProductResponse>($"/api/v1/catalog/products/{product.Id}"))!;
        Assert.Null(orphan.CategoryId);

        // Deleting the product cascades its placement.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/catalog/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/catalog/sales-menu-products/{placement.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/catalog/sales-menus/{menu.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/catalog/modifier-groups/{modifierGroup.Id}")).StatusCode);
    }

    [Fact]
    public async Task Invalid_requests_return_400()
    {
        using var client = await AuthTestHelper.CreateAdminClientAsync(_factory);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            "", "Not A Slug", Guid.Empty, -1, null, null, null, true, null, 9, -1, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            "Món mồ côi", null, Guid.NewGuid(), 1000, null, null, null, true, null, null, null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/catalog/sales-menus",
            new CreateSalesMenuRequest("Thuc Don", "Sai mã", true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/catalog/modifier-groups",
            new CreateModifierGroupRequest("Rau", "radio", true, []))).StatusCode);
    }

    [Fact]
    public async Task Drag_and_drop_reorder_renumbers_and_badge_color_reaches_the_public_snapshot()
    {
        using var client = await AuthTestHelper.CreateAdminClientAsync(_factory);
        var suffix = Guid.NewGuid().ToString("n")[..8];

        var group = await CreateAsync<CategoryResponse>(client, "/api/v1/catalog/categories", new CreateCategoryRequest($"Nhóm {suffix}", null, 1, true));
        var first = await CreateAsync<CategoryResponse>(client, "/api/v1/catalog/categories", new CreateCategoryRequest($"A {suffix}", group.Id, 1, true));
        var second = await CreateAsync<CategoryResponse>(client, "/api/v1/catalog/categories", new CreateCategoryRequest($"B {suffix}", group.Id, 2, true));

        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync("/api/v1/catalog/categories/reorder",
            new ReorderCategoriesRequest(group.Id, [second.Id, first.Id]))).StatusCode);
        Assert.Equal(1, (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/catalog/categories/{second.Id}"))!.SortOrder);
        Assert.Equal(2, (await client.GetFromJsonAsync<CategoryResponse>($"/api/v1/catalog/categories/{first.Id}"))!.SortOrder);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/v1/catalog/categories/reorder",
            new ReorderCategoriesRequest(null, [first.Id]))).StatusCode);

        var p1 = await CreateAsync<ProductResponse>(client, "/api/v1/catalog/products", new CreateProductRequest(
            $"Món 1 {suffix}", null, first.Id, 15500.5m, null, null, null, true, "Bán chạy nhất", null, null, [], [], BadgeColor: "red"));
        var p2 = await CreateAsync<ProductResponse>(client, "/api/v1/catalog/products", new CreateProductRequest(
            $"Món 2 {suffix}", null, first.Id, 20000, null, null, null, true, null, null, null, [], []));
        Assert.Equal(15500.5m, p1.Price);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            $"Món 3 {suffix}", null, first.Id, 1000, null, null, null, true, "Mới", null, null, [], [], BadgeColor: "#ff0000"))).StatusCode);

        var menu = await CreateAsync<SalesMenuResponse>(client, "/api/v1/catalog/sales-menus", new CreateSalesMenuRequest($"reorder-{suffix}", "Thực đơn sắp xếp", true));
        var mp1 = await CreateAsync<SalesMenuProductResponse>(client, "/api/v1/catalog/sales-menu-products", new CreateSalesMenuProductRequest(menu.Id, p1.Id, null, 0, true));
        var mp2 = await CreateAsync<SalesMenuProductResponse>(client, "/api/v1/catalog/sales-menu-products", new CreateSalesMenuProductRequest(menu.Id, p2.Id, null, 1, true));

        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync("/api/v1/catalog/sales-menu-products/reorder",
            new ReorderSalesMenuProductsRequest(menu.Id, [mp2.Id, mp1.Id]))).StatusCode);

        using var anonymous = _factory.CreateClient();
        var snapshot = (await anonymous.GetFromJsonAsync<PublicCatalogResponse>("/api/v1/catalog/public"))!;
        Assert.Equal([mp2.Id, mp1.Id], snapshot.SalesMenuProducts.Where(mp => mp.SalesMenuId == menu.Id).Select(mp => mp.Id));
        Assert.Equal("red", Assert.Single(snapshot.Products, p => p.Id == p1.Id).BadgeColor);
    }

    [Fact]
    public async Task Menus_reorder_renumbers_and_the_public_snapshot_follows_the_order()
    {
        using var client = await AuthTestHelper.CreateAdminClientAsync(_factory);
        var suffix = Guid.NewGuid().ToString("n")[..8];

        var first = await CreateAsync<SalesMenuResponse>(client, "/api/v1/catalog/sales-menus", new CreateSalesMenuRequest($"m1-{suffix}", "Một", true));
        var second = await CreateAsync<SalesMenuResponse>(client, "/api/v1/catalog/sales-menus", new CreateSalesMenuRequest($"m2-{suffix}", "Hai", true));
        Assert.True(second.SortOrder > first.SortOrder);

        var all = (await client.GetFromJsonAsync<PagedResult<SalesMenuResponse>>("/api/v1/catalog/sales-menus?pageSize=200"))!.Items;
        var newOrder = all.Select(m => m.Id).Where(id => id != second.Id).Prepend(second.Id).ToList();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync("/api/v1/catalog/sales-menus/reorder",
            new ReorderSalesMenusRequest(newOrder))).StatusCode);

        var reordered = (await client.GetFromJsonAsync<PagedResult<SalesMenuResponse>>("/api/v1/catalog/sales-menus?pageSize=200"))!.Items;
        Assert.Equal(newOrder, reordered.Select(m => m.Id));
        Assert.Equal(Enumerable.Range(1, reordered.Count), reordered.Select(m => m.SortOrder));

        using var anonymous = _factory.CreateClient();
        var snapshot = (await anonymous.GetFromJsonAsync<PublicCatalogResponse>("/api/v1/catalog/public"))!;
        Assert.Equal(second.Id, snapshot.SalesMenus[0].Id);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/v1/catalog/sales-menus/reorder",
            new ReorderSalesMenusRequest([Guid.NewGuid()]))).StatusCode);
    }

    [Fact]
    public async Task Admin_endpoints_require_authentication_but_the_public_snapshot_does_not()
    {
        using var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/catalog/products")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/v1/catalog/public")).StatusCode);
    }

    private static async Task<T> CreateAsync<T>(HttpClient client, string url, object request)
    {
        var response = await client.PostAsJsonAsync(url, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
