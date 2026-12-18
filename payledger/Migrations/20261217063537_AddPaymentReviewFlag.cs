using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace payledger.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentReviewFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RequiresReview",
                table: "Payments",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RequiresReview",
                table: "Payments");
        }
    }
}
