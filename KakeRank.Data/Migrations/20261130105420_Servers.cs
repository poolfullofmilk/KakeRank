using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KakeRank.Data.Migrations;

public partial class Servers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Rolls_RolledAt", schema: "kakerank", table: "Rolls");

        migrationBuilder.DropIndex(name: "IX_Gains_GainedAt", schema: "kakerank", table: "Gains");

        // Every Saved Row Came From A.T.F.P.A., The First Server

        migrationBuilder.AddColumn<long>(
            name: "GuildId",
            schema: "kakerank",
            table: "Rolls",
            type: "bigint",
            nullable: false,
            defaultValue: 1571861033012822058L
        );

        migrationBuilder.AddColumn<long>(
            name: "GuildId",
            schema: "kakerank",
            table: "Gains",
            type: "bigint",
            nullable: false,
            defaultValue: 1571861033012822058L
        );

        migrationBuilder.CreateIndex(
            name: "IX_Rolls_GuildId_RolledAt",
            schema: "kakerank",
            table: "Rolls",
            columns: ["GuildId", "RolledAt"]
        );

        migrationBuilder.CreateIndex(
            name: "IX_Gains_GuildId_GainedAt",
            schema: "kakerank",
            table: "Gains",
            columns: ["GuildId", "GainedAt"]
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Rolls_GuildId_RolledAt",
            schema: "kakerank",
            table: "Rolls"
        );

        migrationBuilder.DropIndex(
            name: "IX_Gains_GuildId_GainedAt",
            schema: "kakerank",
            table: "Gains"
        );

        migrationBuilder.DropColumn(name: "GuildId", schema: "kakerank", table: "Rolls");

        migrationBuilder.DropColumn(name: "GuildId", schema: "kakerank", table: "Gains");

        migrationBuilder.CreateIndex(
            name: "IX_Rolls_RolledAt",
            schema: "kakerank",
            table: "Rolls",
            column: "RolledAt"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Gains_GainedAt",
            schema: "kakerank",
            table: "Gains",
            column: "GainedAt"
        );
    }
}
