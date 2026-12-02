using System.Globalization;
using BuildingManager.Orleans.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BuildingManager.Api.Reports;

public class SemiAnnualReportGenerator
{
    static SemiAnnualReportGenerator() => QuestPDF.Settings.License = LicenseType.Community;

    public byte[] GeneratePdf(SemiAnnualReportData data, string? commentary, string? recommendations, string? preparedBy)
    {
        var periodLabel = data.Half == 1 ? $"H1 {data.Year} (Jan – Jun)" : $"H2 {data.Year} (Jul – Dec)";

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(text => text.FontSize(9.5f));

                page.Header().Column(header =>
                {
                    header.Item().Text($"Semi-Annual Activity & Financial Report — {periodLabel}").FontSize(15).SemiBold();
                    header.Item().Text($"{data.BuildingName} · {data.Address}").FontSize(9).FontColor(Colors.Grey.Darken2);
                });

                page.Content().PaddingVertical(12).Column(column =>
                {
                    column.Spacing(12);

                    column.Item().Text("1. Financial Summary").FontSize(12).SemiBold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });
                        MetricRow(table, "Total income", Money(data.TotalIncome));
                        MetricRow(table, "Total expenses", Money(data.TotalExpenses));
                        MetricRow(table, "Period balance", Money(data.Balance));
                        MetricRow(table, "Collection rate", $"{data.CollectionRate.ToString("N1", CultureInfo.InvariantCulture)}%");
                        MetricRow(table, "Current outstanding receivables", Money(data.OutstandingReceivables));
                    });

                    if (data.ExpensesByCategory.Count > 0)
                    {
                        column.Item().Text("Expenses by category").FontSize(10.5f).SemiBold();
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.RelativeColumn(3);
                                cols.RelativeColumn(1);
                                cols.RelativeColumn(2);
                            });
                            table.Header(h =>
                            {
                                HeaderCell(h, "Category");
                                HeaderCell(h, "Entries");
                                HeaderCell(h, "Amount (RSD)");
                            });
                            foreach (var cat in data.ExpensesByCategory)
                            {
                                DataCell(table, cat.Category.ToString());
                                DataCell(table, cat.Count.ToString(CultureInfo.InvariantCulture));
                                DataCell(table, Number(cat.Amount));
                            }
                        });
                    }

                    column.Item().Text("2. Maintenance & 48-Hour Emergency Compliance").FontSize(12).SemiBold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });
                        MetricRow(table, "Work orders opened / completed / still open",
                            $"{data.WorkOrdersOpened} / {data.WorkOrdersCompleted} / {data.WorkOrdersOpen}");
                        MetricRow(table, "Emergencies (within 48h / breached)",
                            $"{data.EmergencyCount} ({data.EmergenciesResolvedWithin48Hours} within 48h, {data.EmergenciesBreached48Hours} breached)");
                        MetricRow(table, "Recorded maintenance cost", Money(data.TotalMaintenanceCost));
                    });

                    if (data.WorkOrders.Count > 0)
                    {
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(4);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(2);
                            });
                            table.Header(h =>
                            {
                                HeaderCell(h, "Ref");
                                HeaderCell(h, "Problem");
                                HeaderCell(h, "Status");
                                HeaderCell(h, "Contractor");
                                HeaderCell(h, "Cost (RSD)");
                            });
                            foreach (var w in data.WorkOrders.Take(30))
                            {
                                DataCell(table, w.ReferenceNumber + (w.IsEmergency ? " *" : ""));
                                DataCell(table, w.Title);
                                DataCell(table, w.Status.ToString());
                                DataCell(table, w.AssignedToName ?? "-");
                                DataCell(table, w.ActualCost is { } c ? Number(c) : "-");
                            }
                        });
                    }

                    column.Item().Text("3. Owners' Assemblies & Legal Deadlines").FontSize(12).SemiBold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });
                        MetricRow(table, "Assemblies held / reached quorum / decisions adopted",
                            $"{data.AssembliesHeld} / {data.AssembliesWithQuorum} / {data.DecisionsAdopted}");
                        MetricRow(table, "Legal deadlines (completed in period / open / overdue)",
                            $"{data.DeadlinesCompleted} / {data.DeadlinesOpen} / {data.DeadlinesOverdue}");
                    });

                    if (data.Assemblies.Count > 0)
                    {
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(3);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(2);
                            });
                            table.Header(h =>
                            {
                                HeaderCell(h, "Date");
                                HeaderCell(h, "Location");
                                HeaderCell(h, "Quorum");
                                HeaderCell(h, "Decisions");
                            });
                            foreach (var a in data.Assemblies)
                            {
                                DataCell(table, a.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
                                DataCell(table, a.Location);
                                DataCell(table, a.QuorumAchieved == true ? "Reached" : a.QuorumAchieved == false ? "Not reached" : a.Status.ToString());
                                DataCell(table, $"{a.DecisionsPassed} adopted / {a.DecisionsFailed} rejected");
                            }
                        });
                    }

                    if (!string.IsNullOrWhiteSpace(commentary))
                    {
                        column.Item().Text("4. Manager Commentary").FontSize(12).SemiBold();
                        column.Item().Text(commentary.Trim());
                    }

                    if (!string.IsNullOrWhiteSpace(recommendations))
                    {
                        column.Item().Text("5. Recommendations for Next Period").FontSize(12).SemiBold();
                        column.Item().Text(recommendations.Trim());
                    }

                    column.Item().PaddingTop(20).Row(row =>
                    {
                        row.RelativeItem().Text($"Prepared by: {preparedBy ?? "Building Manager"}");
                        row.RelativeItem().AlignRight().Text($"Date: {data.GeneratedAtUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}");
                    });
                });

                page.Footer().Row(footer =>
                {
                    footer.RelativeItem().Text("Building Manager — Semi-Annual Report (ZOSZ Art. 50)").FontSize(8).FontColor(Colors.Grey.Darken1);
                    footer.RelativeItem().AlignRight().Text(text =>
                    {
                        text.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                });
            });
        }).GeneratePdf();
    }

    private static void HeaderCell(TableCellDescriptor header, string text) =>
        header.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text(text).SemiBold();

    private static void DataCell(TableDescriptor table, string text) =>
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten4).Padding(4).Text(text);

    private static void MetricRow(TableDescriptor table, string label, string value)
    {
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(4).Text(label).SemiBold();
        table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten3).Padding(4).Text(value);
    }

    private static string Number(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => $"{Number(value)} RSD";
}
