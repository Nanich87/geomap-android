namespace GeoMap.Core.Export
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Text;
    using GeoMap.Core.Gnss;
    using GeoMap.Core.Resources;
    using GeoMap.Core.Survey;

    /// <summary>Writes the control measurements as a page to read, print or save as PDF, and as a table for a spreadsheet.</summary>
    public static class CheckReport
    {
        private const string Style =
            "body{font:13px sans-serif;color:#000;background:#fff;margin:16px}h1{font-size:20px;margin:0 0 4px}" +
            "table{border-collapse:collapse;margin-top:12px}th,td{border:1px solid #888;padding:3px 6px;text-align:left;vertical-align:top}" +
            "th{background:#eee}.n{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}.bad{color:#b00020;font-weight:bold}" +
            ".wide{overflow-x:auto}tr{break-inside:avoid}@page{size:A4 landscape;margin:10mm}@media print{body{margin:0;font-size:9px}.wide{overflow:visible}}";

        /// <summary>The report as one HTML page, in the language of the app.</summary>
        /// <param name="project">The project's name.</param>
        /// <param name="checks">The control measurements, in measuring order.</param>
        /// <param name="created">When the report is made; its offset is used for all times.</param>
        /// <returns>The file's bytes.</returns>
        public static byte[] Html(string project, IReadOnlyList<PointCheck> checks, DateTimeOffset created)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
              .Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>")
              .Append(E(CoreStrings.CheckReportTitle)).Append(" – ").Append(E(project)).Append("</title><style>").Append(Style).Append("</style></head><body>\n");
            sb.Append("<h1>").Append(E(CoreStrings.CheckReportTitle)).Append("</h1>\n<div>")
              .Append(E(CoreStrings.CheckReportProject)).Append(": <b>").Append(E(project)).Append("</b><br>")
              .Append(E(CoreStrings.CheckReportCreated)).Append(": ").Append(Time(created, created)).Append("<br>")
              .Append(E(Summary(checks))).Append("</div>\n<div class=\"wide\"><table><thead><tr>");
            string[] titles =
            [
                CoreStrings.CheckReportPoint, CoreStrings.CheckReportTime, CoreStrings.CheckReportSystem, string.Empty, "X, m", "Y, m", "H, m", "ΔS, m",
                CoreStrings.CheckReportTolerance, CoreStrings.CheckReportSolution, CoreStrings.CheckReportCorrections, CoreStrings.CheckReportResult,
            ];
            foreach (var title in titles)
            {
                sb.Append("<th>").Append(E(title)).Append("</th>");
            }

            sb.Append("</tr></thead><tbody>\n");
            foreach (var c in checks)
            {
                sb.Append("<tr>")
                  .Append(Cell(E(c.PointName)))
                  .Append(Cell(Time(c.MeasuredAt, created)))
                  .Append(Cell(E(c.System)))
                  .Append(Cell(E(CoreStrings.CheckReportKnown) + "<br>" + E(CoreStrings.CheckReportMeasured) + "<br><b>Δ</b>"))
                  .Append(Values(c.KnownX, c.MeasuredX, c.DeltaX, !c.IsHorizontalWithin))
                  .Append(Values(c.KnownY, c.MeasuredY, c.DeltaY, !c.IsHorizontalWithin))
                  .Append(Values(c.KnownH, c.MeasuredH, c.DeltaH, c.IsVerticalWithin == false))
                  .Append(Cell(Number(c.Distance), c.IsHorizontalWithin ? "n" : "n bad"))
                  .Append(Cell("ΔS " + Number(c.HorizontalTolerance) + "<br>ΔH " + Number(c.VerticalTolerance), "n"))
                  .Append(Cell(E(c.Quality.ToDisplayText()) + "<br>" + E(Text(CoreStrings.CheckReportEpochs, c.Epochs)) + "<br>" + E(Text(CoreStrings.CheckReportAntenna, Number(c.AntennaHeight)))))
                  .Append(Cell(Corrections(c.Corrections)))
                  .Append(Cell(E(c.IsWithin ? CoreStrings.CheckReportWithin : CoreStrings.CheckReportOutside) + (c.DeltaH is null ? "<br>" + E(CoreStrings.CheckReportNoHeight) : string.Empty), c.IsWithin ? string.Empty : "bad"))
                  .Append("</tr>\n");
            }

            sb.Append("</tbody></table></div>\n<p>").Append(E(CoreStrings.CheckReportDelta)).Append("</p></body></html>\n");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        /// <summary>The control measurements as CSV, with a row for each.</summary>
        /// <param name="checks">The control measurements.</param>
        /// <returns>The file's bytes.</returns>
        public static byte[] Csv(IReadOnlyList<PointCheck> checks)
        {
            var sb = new StringBuilder();
            sb.AppendLine("name,time_utc,system,known_x,known_y,known_h,x,y,h,dx,dy,ds,dh,tol_h,tol_v,within,fix,epochs,antenna_height,corr_age,ref_station,mountpoint,baseline");
            foreach (var c in checks)
            {
                string?[] fields =
                [
                    c.PointName, c.MeasuredAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), c.System,
                    Plain(c.KnownX), Plain(c.KnownY), Plain(c.KnownH), Plain(c.MeasuredX), Plain(c.MeasuredY), Plain(c.MeasuredH),
                    Plain(c.DeltaX), Plain(c.DeltaY), Plain(c.Distance), Plain(c.DeltaH), Plain(c.HorizontalTolerance), Plain(c.VerticalTolerance),
                    c.IsWithin ? "1" : "0", c.Quality.ToString(), c.Epochs.ToString(CultureInfo.InvariantCulture), Plain(c.AntennaHeight),
                    PointExporter.F(c.Corrections?.Age, 1), c.Corrections?.StationId, c.Corrections?.Mountpoint, PointExporter.F(c.Corrections?.Baseline, 0),
                ];
                sb.AppendLine(string.Join(',', fields.Select(PointExporter.CsvField)));
            }

            return PointExporter.WithBom(sb.ToString());
        }

        /// <summary>How many are within the tolerances, and the largest differences.</summary>
        /// <param name="checks">The control measurements.</param>
        /// <returns>The sentence.</returns>
        private static string Summary(IReadOnlyList<PointCheck> checks)
        {
            var heights = checks.Where(c => c.DeltaH is not null).Select(c => Math.Abs(c.DeltaH!.Value)).ToList();
            return Text(
                CoreStrings.CheckReportSummary,
                checks.Count,
                checks.Count(c => c.IsWithin),
                Number(checks.Count > 0 ? checks.Max(c => c.Distance) : null),
                Number(heights.Count > 0 ? heights.Max() : null));
        }

        /// <summary>The source of the corrections and their age, on separate lines.</summary>
        /// <param name="i">The corrections, if any.</param>
        /// <returns>The HTML.</returns>
        private static string Corrections(CorrectionInfo? i)
        {
            if (i is null)
            {
                return "—";
            }

            var lines = new List<string>();
            if (i.Mountpoint is not null)
            {
                lines.Add(i.Mountpoint);
            }

            if (i.StationId is not null)
            {
                lines.Add(Text(CoreStrings.CheckReportStation, i.StationId));
            }

            if (i.Baseline is double b)
            {
                lines.Add($"{(b / 1000).ToString("0.0", CultureInfo.InvariantCulture)} km");
            }

            if (i.Age is double a)
            {
                lines.Add(Text(CoreStrings.CheckReportAge, a.ToString("0.0", CultureInfo.InvariantCulture)));
            }

            return string.Join("<br>", lines.Select(E));
        }

        /// <summary>A cell with the known and measured values and their difference.</summary>
        /// <param name="known">The known value, if any.</param>
        /// <param name="measured">The measured value, if any.</param>
        /// <param name="delta">The difference, if any.</param>
        /// <param name="bad">Whether the difference is too large.</param>
        /// <returns>The HTML.</returns>
        private static string Values(double? known, double? measured, double? delta, bool bad)
        {
            var d = delta?.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) ?? "—";
            return Cell($"{Number(known)}<br>{Number(measured)}<br><b{(bad ? " class=\"bad\"" : string.Empty)}>{d}</b>", "n");
        }

        /// <summary>A table cell.</summary>
        /// <param name="html">The content, already escaped.</param>
        /// <param name="css">The CSS classes, if any.</param>
        /// <returns>The HTML.</returns>
        private static string Cell(string html, string css = "")
        {
            return css.Length > 0 ? $"<td class=\"{css}\">{html}</td>" : $"<td>{html}</td>";
        }

        /// <summary>Metres with millimetres; "—" for null.</summary>
        /// <param name="v">The value, if any.</param>
        /// <returns>The text.</returns>
        private static string Number(double? v)
        {
            return v?.ToString("0.000", CultureInfo.InvariantCulture) ?? "—";
        }

        /// <summary>Metres with millimetres; empty for null.</summary>
        /// <param name="v">The value, if any.</param>
        /// <returns>The text.</returns>
        private static string Plain(double? v)
        {
            return PointExporter.F(v, 3);
        }

        /// <summary>A time in the report's time zone.</summary>
        /// <param name="t">The time.</param>
        /// <param name="created">When the report is made.</param>
        /// <returns>The text.</returns>
        private static string Time(DateTimeOffset t, DateTimeOffset created)
        {
            return t.ToOffset(created.Offset).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>A text from the resources with its values.</summary>
        /// <param name="format">The text.</param>
        /// <param name="args">The values.</param>
        /// <returns>The filled text.</returns>
        private static string Text(string format, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, format, args);
        }

        /// <summary>Text made safe for HTML.</summary>
        /// <param name="s">The text.</param>
        /// <returns>The escaped text.</returns>
        private static string E(string s)
        {
            return WebUtility.HtmlEncode(s);
        }
    }
}
