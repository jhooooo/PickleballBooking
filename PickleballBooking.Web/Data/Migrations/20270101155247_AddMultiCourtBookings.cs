using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PickleballBooking.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiCourtBookings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ParentBookingId",
                table: "Bookings",
                type: "bigint",
                nullable: true);

            migrationBuilder.Sql("""
                EXEC(N'
                IF EXISTS (
                    SELECT 1 FROM [Bookings]
                    WHERE [CancelledUtc] IS NULL
                    GROUP BY [UserId], [StartUtc]
                    HAVING COUNT(*) > 2
                )
                    THROW 51001, ''Cannot merge more than two active courts in one booking.'', 1;

                WITH [GroupedBookings] AS (
                    SELECT [Id],
                        MIN([Id]) OVER (PARTITION BY [UserId], [StartUtc]) AS [FirstId]
                    FROM [Bookings]
                    WHERE [CancelledUtc] IS NULL
                )
                UPDATE [booking]
                SET [ParentBookingId] = [grouped].[FirstId]
                FROM [Bookings] AS [booking]
                INNER JOIN [GroupedBookings] AS [grouped] ON [booking].[Id] = [grouped].[Id]
                WHERE [grouped].[Id] <> [grouped].[FirstId];
                ');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_ParentBookingId",
                table: "Bookings",
                column: "ParentBookingId");

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_Bookings_ParentBookingId",
                table: "Bookings",
                column: "ParentBookingId",
                principalTable: "Bookings",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Bookings] WHERE [ParentBookingId] IS NOT NULL)
                    THROW 51002, 'Cannot roll back multi-court bookings without resolving grouped bookings.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Bookings_ParentBookingId",
                table: "Bookings");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_ParentBookingId",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "ParentBookingId",
                table: "Bookings");
        }
    }
}
