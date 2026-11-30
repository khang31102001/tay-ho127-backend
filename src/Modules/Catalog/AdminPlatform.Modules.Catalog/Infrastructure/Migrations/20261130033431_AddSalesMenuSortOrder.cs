using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdminPlatform.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesMenuSortOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Viết bằng SQL "IF NOT EXISTS": DB UAT/production có thể đã được thêm cột bằng script tay
            // (document/04-nghiep-vu/de-xuat/EXPLORER-KEO-THA-THUC-DON.md) trước khi deploy bản này.
            migrationBuilder.Sql(
                "ALTER TABLE catalog.sales_menus ADD COLUMN IF NOT EXISTS sort_order integer NOT NULL DEFAULT 0;");

            // Đánh số 1..n theo ngày tạo (giữ nguyên thứ tự đang hiển thị trên Site) — chỉ khi chưa được sắp,
            // để không ghi đè thứ tự Admin đã kéo-thả.
            migrationBuilder.Sql(@"
UPDATE catalog.sales_menus AS m
SET sort_order = s.rn
FROM (SELECT id, ROW_NUMBER() OVER (ORDER BY created_at_utc, id) AS rn FROM catalog.sales_menus) AS s
WHERE m.id = s.id
  AND NOT EXISTS (SELECT 1 FROM catalog.sales_menus WHERE sort_order <> 0);");

            migrationBuilder.Sql(
                "CREATE INDEX IF NOT EXISTS ix_sales_menus_sort_order ON catalog.sales_menus (sort_order);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sales_menus_sort_order",
                schema: "catalog",
                table: "sales_menus");

            migrationBuilder.DropColumn(
                name: "sort_order",
                schema: "catalog",
                table: "sales_menus");
        }
    }
}
