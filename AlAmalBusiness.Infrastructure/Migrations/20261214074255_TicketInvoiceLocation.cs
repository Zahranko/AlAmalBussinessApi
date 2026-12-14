using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlAmalBusiness.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TicketInvoiceLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InvoiceLocationId",
                table: "Tickets",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TicketInvoiceLocations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketInvoiceLocations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_InvoiceLocationId",
                table: "Tickets",
                column: "InvoiceLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketInvoiceLocations_Name",
                table: "TicketInvoiceLocations",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Tickets_TicketInvoiceLocations_InvoiceLocationId",
                table: "Tickets",
                column: "InvoiceLocationId",
                principalTable: "TicketInvoiceLocations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tickets_TicketInvoiceLocations_InvoiceLocationId",
                table: "Tickets");

            migrationBuilder.DropTable(
                name: "TicketInvoiceLocations");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_InvoiceLocationId",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "InvoiceLocationId",
                table: "Tickets");
        }
    }
}
