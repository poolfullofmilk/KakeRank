using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KakeRank.Data.Migrations;

public partial class PlayersAndSources : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "OwnedBy",
            schema: "kakerank",
            table: "Rolls",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true
        );

        migrationBuilder.AddColumn<int>(
            name: "Source",
            schema: "kakerank",
            table: "Gains",
            type: "int",
            nullable: false,
            defaultValue: 0
        );

        // History Is Read Again, Every Payout With Its Source
        migrationBuilder.Sql("DELETE FROM [kakerank].[Gains]");

        migrationBuilder.CreateTable(
            name: "Players",
            schema: "kakerank",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false),
                Username = table.Column<string>(
                    type: "nvarchar(64)",
                    maxLength: 64,
                    nullable: false
                ),
                DisplayName = table.Column<string>(
                    type: "nvarchar(64)",
                    maxLength: 64,
                    nullable: false
                ),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Players", x => x.Id);
            }
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Players", schema: "kakerank");

        migrationBuilder.DropColumn(name: "OwnedBy", schema: "kakerank", table: "Rolls");

        migrationBuilder.DropColumn(name: "Source", schema: "kakerank", table: "Gains");
    }
}
