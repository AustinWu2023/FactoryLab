using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FactoryLab.Modules.Monitoring.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "monitoring");

            migrationBuilder.CreateTable(
                name: "device_snapshots",
                schema: "monitoring",
                columns: table => new
                {
                    device_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    factory_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    line_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    device_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    run_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    connection = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    last_message_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    data = table.Column<string>(type: "jsonb", nullable: true),
                    timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    message_count = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_device_snapshots", x => x.device_key);
                });

            migrationBuilder.CreateIndex(
                name: "ix_device_snapshots_run_id",
                schema: "monitoring",
                table: "device_snapshots",
                column: "run_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "device_snapshots",
                schema: "monitoring");
        }
    }
}
