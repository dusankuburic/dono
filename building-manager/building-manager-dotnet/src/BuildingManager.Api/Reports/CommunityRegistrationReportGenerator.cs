using System.Globalization;
using BuildingManager.Orleans.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BuildingManager.Api.Reports;

public class CommunityRegistrationReportGenerator
{
    static CommunityRegistrationReportGenerator() => QuestPDF.Settings.License = LicenseType.Community;

    public byte[] ApplicationPdf(BuildingSummary summary, BuildingInfo info, CommunityRegistrationInfo registration)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(40);
                page.DefaultTextStyle(text => text.FontSize(10));

                page.Header().Column(header =>
                {
                    header.Item().Text("Application for Registration of Residential Community").FontSize(16).SemiBold();
                    header.Item().Text("Law on Housing and Building Maintenance (ZOSZ) — 15-day statutory filing").FontSize(9).FontColor(Colors.Grey.Darken2);
                });

                page.Content().PaddingVertical(14).Column(column =>
                {
                    column.Spacing(12);

                    column.Item().Text("1. Residential Community & Building Data").FontSize(12).SemiBold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(3);
                        });

                        Field(table, "Legal name", registration.LegalName);
                        Field(table, "Address", $"{info.Street} {info.StreetNumber}, {info.PostalCode} {info.City}".Trim());
                        Field(table, "Units / Floors", $"{summary.UnitCount} units · {info.TotalFloors} floors");
                        Field(table, "Total area", $"{info.TotalAreaM2.ToString("N2", CultureInfo.InvariantCulture)} m²");
                        Field(table, "Registration status", registration.Status.ToString());
                    });

                    column.Item().Text("2. Manager & Assembly Decision").FontSize(12).SemiBold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(3);
                        });

                        Field(table, "Appointed manager", registration.ManagerName ?? "-");
                        Field(table, "Manager ID / License", registration.ManagerIdNumber ?? "-");
                        Field(table, "First assembly date", FormatDate(registration.FirstAssemblyDateUtc));
                        Field(table, "15-day filing deadline", FormatDate(registration.DeadlineAtUtc));
                        Field(table, "Assembly decision number", registration.AssemblyDecisionNumber ?? "-");
                    });

                    column.Item().Text("3. Registration Milestones").FontSize(12).SemiBold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(3);
                        });

                        Field(table, "Submitted on", FormatDate(registration.SubmittedAtUtc));
                        Field(table, "Registered on", FormatDate(registration.RegisteredAtUtc));
                        Field(table, "Registration number (MB)", registration.RegistrationNumber ?? "-");
                        Field(table, "Tax ID (PIB)", registration.TaxId ?? "-");
                        Field(table, "Bank account", registration.BankAccount ?? "-");
                    });

                    column.Item().Text("4. Required Enclosures Checklist").FontSize(12).SemiBold();
                    column.Item().Column(list =>
                    {
                        list.Spacing(4);
                        list.Item().Text("[  ] Signed minutes and assembly decision appointing the building manager");
                        list.Item().Text("[  ] Copy of manager's ID card (or professional manager license)");
                        list.Item().Text("[  ] Building permit / cadastre extract (optional)");
                        list.Item().Text("[  ] Proof of administrative fee payment");
                    });

                    if (!string.IsNullOrWhiteSpace(registration.Notes))
                    {
                        column.Item().Text("5. Notes").FontSize(12).SemiBold();
                        column.Item().Text(registration.Notes);
                    }

                    column.Item().PaddingTop(28).Row(row =>
                    {
                        row.RelativeItem().Column(sig =>
                        {
                            sig.Item().Text($"Date: {DateTime.UtcNow.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}");
                        });
                        row.RelativeItem().AlignRight().Column(sig =>
                        {
                            sig.Item().Text("_______________________________");
                            sig.Item().AlignCenter().Text("Building Manager Signature").FontSize(9).FontColor(Colors.Grey.Darken2);
                        });
                    });
                });

                page.Footer().AlignRight()
                    .Text($"Generated {DateTime.UtcNow.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)} · Building Manager")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        }).GeneratePdf();
    }

    private static void Field(TableDescriptor table, string label, string value)
    {
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(label).SemiBold();
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(5).Text(value);
    }

    private static string FormatDate(DateTime? utc) =>
        utc is { } d ? d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "-";
}
