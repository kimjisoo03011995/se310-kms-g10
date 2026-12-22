using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIngredientDeclaredAllergens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeclaredAllergens",
                table: "ingredients",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeclaredAllergens",
                table: "ingredients");
        }
    }
}
