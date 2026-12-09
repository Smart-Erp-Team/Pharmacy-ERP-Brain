using Microsoft.EntityFrameworkCore.Migrations;
using PharmacyERP.Infrastructure.Persistence.Triggers;

#nullable disable

namespace PharmacyERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBranchLocalNodePurgeFunction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(BranchLocalNodePurgeSql.CreateFunctionSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(BranchLocalNodePurgeSql.DropFunctionSql);
        }
    }
}