using AdminPlatform.Common.Pagination;
using AdminPlatform.Modules.Catalog.Application;
using AdminPlatform.Modules.Catalog.Application.Categories;
using AdminPlatform.Modules.Catalog.Application.Products;
using AdminPlatform.Modules.Catalog.Application.SalesMenuProducts;
using AdminPlatform.Modules.Catalog.Application.SalesMenus;
using AdminPlatform.Modules.Catalog.Infrastructure;
using AdminPlatform.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace AdminPlatform.UnitTests.Catalog;

public class CatalogServiceTests
{
    private static ICatalogDbContext NewDb() =>
        new CatalogDbContext(new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Category_tree_is_limited_to_three_levels()
    {
        var sut = new CategoryService(NewDb());
        var group = await sut.CreateAsync(new CreateCategoryRequest("Món ăn", null, 1, true), None);
        var category = await sut.CreateAsync(new CreateCategoryRequest("Bánh cuốn", group.Id, 1, true), None);
        var subCategory = await sut.CreateAsync(new CreateCategoryRequest("Bánh cuốn nhân", category.Id, 1, true), None);

        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.CreateAsync(new CreateCategoryRequest("Too deep", subCategory.Id, 1, true), None));
    }

    [Fact]
    public async Task Moving_a_subtree_must_keep_the_depth_limit_and_cannot_create_a_cycle()
    {
        var sut = new CategoryService(NewDb());
        var group = await sut.CreateAsync(new CreateCategoryRequest("Món ăn", null, 1, true), None);
        var category = await sut.CreateAsync(new CreateCategoryRequest("Bánh cuốn", group.Id, 1, true), None);
        var otherGroup = await sut.CreateAsync(new CreateCategoryRequest("Đồ uống", null, 2, true), None);
        var otherCategory = await sut.CreateAsync(new CreateCategoryRequest("Nước", otherGroup.Id, 1, true), None);

        // "Món ăn" has 2 levels; under "Nước" (depth 2) it would reach depth 4.
        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.UpdateAsync(group.Id, new UpdateCategoryRequest("Món ăn", otherCategory.Id, 1, true), None));

        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.UpdateAsync(group.Id, new UpdateCategoryRequest("Món ăn", category.Id, 1, true), None));

        var moved = await sut.UpdateAsync(category.Id, new UpdateCategoryRequest("Bánh cuốn", otherGroup.Id, 3, false), None);
        Assert.Equal(otherGroup.Id, moved.ParentId);
        Assert.False(moved.IsActive);
    }

    [Fact]
    public async Task Deleting_a_category_moves_children_up_and_leaves_products_uncategorized()
    {
        var db = NewDb();
        var categories = new CategoryService(db);
        var group = await categories.CreateAsync(new CreateCategoryRequest("Món ăn", null, 1, true), None);
        var leaf = await categories.CreateAsync(new CreateCategoryRequest("Bánh cuốn", group.Id, 1, true), None);
        var product = await new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup()).CreateAsync(ProductRequest("Bánh cuốn thịt", leaf.Id), None);

        Assert.Equal(new CategoryDeleteImpactResponse(1, 0), await categories.GetDeleteImpactAsync(group.Id, None));
        await categories.DeleteAsync(group.Id, None);
        Assert.Null((await categories.GetByIdAsync(leaf.Id, None)).ParentId);

        Assert.Equal(new CategoryDeleteImpactResponse(0, 1), await categories.GetDeleteImpactAsync(leaf.Id, None));
        await categories.DeleteAsync(leaf.Id, None);
        Assert.Null((await db.Products.AsNoTracking().SingleAsync(p => p.Id == product.Id)).CategoryId);
    }

    [Fact]
    public async Task Product_slug_is_generated_unique_and_kept_on_rename()
    {
        var db = NewDb();
        var category = await new CategoryService(db).CreateAsync(new CreateCategoryRequest("Bánh cuốn", null, 1, true), None);
        var sut = new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup());

        var first = await sut.CreateAsync(ProductRequest("Bánh cuốn thịt", category.Id), None);
        var second = await sut.CreateAsync(ProductRequest("Bánh cuốn thịt", category.Id), None);
        Assert.Equal("banh-cuon-thit", first.Slug);
        Assert.Equal("banh-cuon-thit-2", second.Slug);

        var renamed = await sut.UpdateAsync(first.Id, UpdateRequest("Bánh cuốn thịt đặc biệt", category.Id, slug: null), None);
        Assert.Equal("banh-cuon-thit", renamed.Slug);

        await Assert.ThrowsAsync<ConflictException>(
            () => sut.UpdateAsync(first.Id, UpdateRequest("Bánh cuốn", category.Id, slug: "banh-cuon-thit-2"), None));
    }

    [Fact]
    public async Task Product_content_is_sanitized_kept_when_null_and_left_out_of_lists()
    {
        var db = NewDb();
        var category = await new CategoryService(db).CreateAsync(new CreateCategoryRequest("Bánh cuốn", null, 1, true), None);
        var sut = new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup());

        var created = await sut.CreateAsync(ProductRequest("Bánh cuốn thịt", category.Id) with
        {
            Content = "<p>Nhân <strong>thịt</strong></p><script>alert(1)</script>",
        }, None);
        Assert.Equal("<p>Nhân <strong>thịt</strong></p>", created.Content);

        var kept = await sut.UpdateAsync(created.Id, UpdateRequest("Bánh cuốn thịt", category.Id, slug: null) with { Content = null }, None);
        Assert.Equal(created.Content, kept.Content);

        var cleared = await sut.UpdateAsync(created.Id, UpdateRequest("Bánh cuốn thịt", category.Id, slug: null) with { Content = "" }, None);
        Assert.Null(cleared.Content);

        var listed = await sut.ListAsync(new PagedRequest(), null, null, None);
        Assert.All(listed.Items, product => Assert.Null(product.Content));
    }

    [Fact]
    public async Task Product_requires_an_existing_category_and_modifier_groups()
    {
        var db = NewDb();
        var category = await new CategoryService(db).CreateAsync(new CreateCategoryRequest("Bánh cuốn", null, 1, true), None);
        var sut = new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup());

        await Assert.ThrowsAsync<BusinessRuleValidationException>(() => sut.CreateAsync(ProductRequest("X", Guid.NewGuid()), None));
        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.CreateAsync(ProductRequest("X", category.Id) with { ModifierGroupIds = [Guid.NewGuid()] }, None));
    }

    [Fact]
    public async Task New_menus_go_last_and_reorder_renumbers_the_whole_list()
    {
        var sut = new SalesMenuService(NewDb());
        var a = await sut.CreateAsync(new CreateSalesMenuRequest("a", "A", true), None);
        var b = await sut.CreateAsync(new CreateSalesMenuRequest("b", "B", true), None);
        var c = await sut.CreateAsync(new CreateSalesMenuRequest("c", "C", false), None);
        Assert.Equal([1, 2, 3], new[] { a.SortOrder, b.SortOrder, c.SortOrder });

        // c lên đầu; b không gửi (danh sách cũ ở client) → xếp sau, giữ thứ tự tương đối.
        await sut.ReorderAsync(new ReorderSalesMenusRequest([c.Id, a.Id]), None);

        var listed = (await sut.ListAsync(new PagedRequest(), null, None)).Items;
        Assert.Equal([c.Id, a.Id, b.Id], listed.Select(m => m.Id));
        Assert.Equal([1, 2, 3], listed.Select(m => m.SortOrder));

        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.ReorderAsync(new ReorderSalesMenusRequest([Guid.NewGuid()]), None));
    }

    [Fact]
    public async Task A_product_can_be_placed_on_a_menu_only_once()
    {
        var db = NewDb();
        var category = await new CategoryService(db).CreateAsync(new CreateCategoryRequest("Bánh cuốn", null, 1, true), None);
        var product = await new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup()).CreateAsync(ProductRequest("Bánh cuốn thịt", category.Id), None);
        var menus = new SalesMenuService(db);
        var menu = await menus.CreateAsync(new CreateSalesMenuRequest("thuc-don-chinh", "Thực đơn chính", true), None);
        var sut = new SalesMenuProductService(db);

        await sut.CreateAsync(new CreateSalesMenuProductRequest(menu.Id, product.Id, null, 1, true), None);

        await Assert.ThrowsAsync<ConflictException>(
            () => sut.CreateAsync(new CreateSalesMenuProductRequest(menu.Id, product.Id, 10000, 2, true), None));
        await Assert.ThrowsAsync<ConflictException>(
            () => menus.CreateAsync(new CreateSalesMenuRequest("thuc-don-chinh", "Trùng mã", true), None));
    }

    [Fact]
    public async Task Reordering_categories_renumbers_siblings_and_keeps_unsent_ones_after()
    {
        var sut = new CategoryService(NewDb());
        var group = await sut.CreateAsync(new CreateCategoryRequest("Món ăn", null, 1, true), None);
        var a = await sut.CreateAsync(new CreateCategoryRequest("A", group.Id, 5, true), None);
        var b = await sut.CreateAsync(new CreateCategoryRequest("B", group.Id, 7, true), None);
        var c = await sut.CreateAsync(new CreateCategoryRequest("C", group.Id, 9, true), None);

        // c lên đầu, b không gửi (danh sách cũ ở client) → xếp sau, giữ thứ tự tương đối.
        await sut.ReorderAsync(new ReorderCategoriesRequest(group.Id, [c.Id, a.Id]), None);

        Assert.Equal(1, (await sut.GetByIdAsync(c.Id, None)).SortOrder);
        Assert.Equal(2, (await sut.GetByIdAsync(a.Id, None)).SortOrder);
        Assert.Equal(3, (await sut.GetByIdAsync(b.Id, None)).SortOrder);
        Assert.Equal(1, (await sut.GetByIdAsync(group.Id, None)).SortOrder);

        // Danh mục của cha khác không được sắp chung.
        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.ReorderAsync(new ReorderCategoriesRequest(null, [a.Id]), None));
    }

    [Fact]
    public async Task Reordering_menu_products_renumbers_only_that_menu()
    {
        var db = NewDb();
        var category = await new CategoryService(db).CreateAsync(new CreateCategoryRequest("Bánh cuốn", null, 1, true), None);
        var products = new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup());
        var p1 = await products.CreateAsync(ProductRequest("Món 1", category.Id), None);
        var p2 = await products.CreateAsync(ProductRequest("Món 2", category.Id), None);
        var menus = new SalesMenuService(db);
        var menu = await menus.CreateAsync(new CreateSalesMenuRequest("chinh", "Chính", true), None);
        var other = await menus.CreateAsync(new CreateSalesMenuRequest("phu", "Phụ", true), None);
        var sut = new SalesMenuProductService(db);

        var first = await sut.CreateAsync(new CreateSalesMenuProductRequest(menu.Id, p1.Id, null, 0, true), None);
        var second = await sut.CreateAsync(new CreateSalesMenuProductRequest(menu.Id, p2.Id, null, 1, true), None);
        var elsewhere = await sut.CreateAsync(new CreateSalesMenuProductRequest(other.Id, p1.Id, null, 0, true), None);

        await sut.ReorderAsync(new ReorderSalesMenuProductsRequest(menu.Id, [second.Id, first.Id]), None);

        Assert.Equal(1, (await sut.GetByIdAsync(second.Id, None)).SortOrder);
        Assert.Equal(2, (await sut.GetByIdAsync(first.Id, None)).SortOrder);
        Assert.Equal(0, (await sut.GetByIdAsync(elsewhere.Id, None)).SortOrder);

        await Assert.ThrowsAsync<BusinessRuleValidationException>(
            () => sut.ReorderAsync(new ReorderSalesMenuProductsRequest(menu.Id, [elsewhere.Id]), None));
        await Assert.ThrowsAsync<NotFoundException>(
            () => sut.ReorderAsync(new ReorderSalesMenuProductsRequest(Guid.NewGuid(), [first.Id]), None));
    }

    [Fact]
    public async Task Badge_color_is_saved_with_the_badge_and_cleared_without_it()
    {
        var db = NewDb();
        var category = await new CategoryService(db).CreateAsync(new CreateCategoryRequest("Bánh cuốn", null, 1, true), None);
        var sut = new ProductService(db, new ProductContentSanitizer(), new FakeCatalogMediaLookup());

        var created = await sut.CreateAsync(ProductRequest("Bánh cuốn thịt", category.Id) with { Badge = "Bán chạy nhất", BadgeColor = "red" }, None);
        Assert.Equal("Bán chạy nhất", created.Badge);
        Assert.Equal("red", created.BadgeColor);
        Assert.Equal("red", (await sut.GetByIdAsync(created.Id, None)).BadgeColor);

        var cleared = await sut.UpdateAsync(created.Id, UpdateRequest("Bánh cuốn thịt", category.Id, null) with { Badge = null, BadgeColor = "red" }, None);
        Assert.Null(cleared.Badge);
        Assert.Null(cleared.BadgeColor);
    }

    private static CreateProductRequest ProductRequest(string name, Guid categoryId) =>
        new(name, null, categoryId, 50000, null, null, null, true, null, null, null, ["media-banh-cuon-dish"], []);

    private static UpdateProductRequest UpdateRequest(string name, Guid categoryId, string? slug) =>
        new(name, slug, categoryId, 55000, 60000, "Mô tả", "<p>Chi tiết</p>", true, "DISH", 4.5m, 10, [], []);
}
