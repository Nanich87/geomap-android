namespace GeoMap.Presentation.Services
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using GeoMap.Core.Calibration;
    using GeoMap.Core.Survey;
    using GeoMap.Presentation.Resources;

    /// <summary>
    /// Site calibration of the current project: control points, options, the computed result and whether it is applied.
    /// Measurements stay in BGS2005/CCS2005; the calibration is applied on top for display and (later) stakeout and export.
    /// Main thread only.
    /// </summary>
    public sealed class CalibrationService
    {
        private const string ActiveKey = "calibration.active";
        private const string HorizontalKey = "calibration.horizontal";
        private const string VerticalKey = "calibration.vertical";
        private const string SystemKey = "calibration.system";

        private readonly ProjectService projects;
        private List<ControlPoint> points = [];

        /// <summary>
        /// Creates the service and loads the open project's calibration; it reloads whenever another project opens.
        /// </summary>
        /// <param name="projects">The projects, whose open project holds the calibration.</param>
        public CalibrationService(ProjectService projects)
        {
            this.projects = projects;
            this.projects.CurrentChanged += (_, _) => Load();
            Load();
        }

        /// <summary>Raised when control points, options, the result or the on/off switch change.</summary>
        public event EventHandler? Changed;

        /// <summary>The control points of the open project.</summary>
        public IReadOnlyList<ControlPoint> ControlPoints => points;

        /// <summary>The chosen calibration methods and tolerances.</summary>
        public CalibrationOptions Options { get; private set; } = new();

        /// <summary>The computed calibration; null without points or when it cannot be computed.</summary>
        public CalibrationResult? Result { get; private set; }

        /// <summary>Why the calibration cannot be computed, for the user; null when it can.</summary>
        public string? Error { get; private set; }

        /// <summary>Name of the local system, e.g. "КС1970 K9" or "Строителна мрежа".</summary>
        public string SystemName { get; private set; } = string.Empty;

        /// <summary>The user turned it on and there is something to apply.</summary>
        public bool IsApplied => IsEnabled && Result is CalibrationResult r && (r.HasHorizontal || r.HasVertical);

        /// <summary>Whether the user switched the calibration on for this project.</summary>
        public bool IsEnabled { get; private set; }

        /// <summary>A value for the UI with a dot as separator; "—" for null.</summary>
        /// <param name="v">The value, if any.</param>
        /// <param name="format">The number format, e.g. "0.000".</param>
        /// <returns>The value as text.</returns>
        public static string Format(double? v, string format = "0.000")
        {
            return v?.ToString(format, CultureInfo.InvariantCulture) ?? "—";
        }

        /// <summary>A measured project point as control point: its ground position (antenna height removed).</summary>
        /// <param name="p">The measured point.</param>
        /// <param name="knownX">The known local X, if any.</param>
        /// <param name="knownY">The known local Y, if any.</param>
        /// <param name="knownH">The known local height, if any.</param>
        /// <returns>The saved control point.</returns>
        public ControlPoint AddFromSurveyPoint(SurveyPoint p, double? knownX, double? knownY, double? knownH)
        {
            var project = projects.Current ?? throw new InvalidOperationException(Strings.NoOpenProject);
            var cp = project.SaveControlPoint(new ControlPoint
            {
                Name = p.Name,
                SourceX = p.X,
                SourceY = p.Y,

                // Ellipsoidal height does not depend on the receiver's geoid model, so it is the stable source.
                SourceH = p.EllipsoidalHeight ?? p.H,
                TargetX = knownX,
                TargetY = knownY,
                TargetH = knownH,
                UseHorizontal = knownX is not null && knownY is not null,
                UseVertical = knownH is not null,
            });
            points.Add(cp);
            Recompute();
            return cp;
        }

        /// <summary>Saves a new or changed control point and computes the calibration again.</summary>
        /// <param name="p">The control point.</param>
        public void Update(ControlPoint p)
        {
            var project = projects.Current ?? throw new InvalidOperationException(Strings.NoOpenProject);
            var saved = project.SaveControlPoint(p);
            var i = points.FindIndex(x => x.Id == p.Id);
            if (i >= 0)
            {
                points[i] = saved;
            }

            Recompute();
        }

        /// <summary>Deletes a control point and computes the calibration again.</summary>
        /// <param name="id">The control point's ID.</param>
        public void Delete(long id)
        {
            projects.Current?.DeleteControlPoint(id);
            points.RemoveAll(p => p.Id == id);
            Recompute();
        }

        /// <summary>Changes the methods, saves them in the project and computes again.</summary>
        /// <param name="horizontal">The horizontal method.</param>
        /// <param name="vertical">The vertical method.</param>
        public void SetOptions(HorizontalMethod horizontal, VerticalMethod vertical)
        {
            Options = Options with { Horizontal = horizontal, Vertical = vertical };
            projects.Current?.SetSetting(HorizontalKey, horizontal.ToString());
            projects.Current?.SetSetting(VerticalKey, vertical.ToString());
            Recompute();
        }

        /// <summary>Switches the calibration on or off for this project.</summary>
        /// <param name="enabled">Whether to apply the calibration.</param>
        public void SetEnabled(bool enabled)
        {
            IsEnabled = enabled;
            projects.Current?.SetSetting(ActiveKey, enabled ? "1" : "0");
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Renames the local system, e.g. "КС1970 K9".</summary>
        /// <param name="name">The new name.</param>
        public void SetSystemName(string name)
        {
            SystemName = name.Trim();
            projects.Current?.SetSetting(SystemKey, SystemName);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>A grid position (CCS2005) in the local system; null when the calibration has no horizontal part or is not applied.</summary>
        /// <param name="x">The CCS2005 X.</param>
        /// <param name="y">The CCS2005 Y.</param>
        /// <returns>The local X and Y, or null.</returns>
        public (double X, double Y)? ToLocal(double x, double y)
        {
            return IsApplied && Result!.HasHorizontal ? Result.TransformHorizontal(x, y) : null;
        }

        /// <summary>
        /// The local height of a grid position and ellipsoidal height; null without an applied height calibration.
        /// </summary>
        /// <param name="x">The CCS2005 X.</param>
        /// <param name="y">The CCS2005 Y.</param>
        /// <param name="ellipsoidalHeight">The ground's ellipsoidal height.</param>
        /// <returns>The local height, or null.</returns>
        public double? ToLocalHeight(double x, double y, double ellipsoidalHeight)
        {
            return IsApplied && Result!.HasVertical ? Result.TransformHeight(x, y, ellipsoidalHeight) : null;
        }

        /// <summary>Loads the open project's control points, options and switch.</summary>
        private void Load()
        {
            var project = projects.Current;
            points = project?.GetControlPoints().ToList() ?? [];
            IsEnabled = project?.GetSetting(ActiveKey) == "1";
            SystemName = project?.GetSetting(SystemKey) ?? string.Empty;
            Options = new CalibrationOptions
            {
                Horizontal = Enum.TryParse<HorizontalMethod>(project?.GetSetting(HorizontalKey), out var h) ? h : HorizontalMethod.Auto,
                Vertical = Enum.TryParse<VerticalMethod>(project?.GetSetting(VerticalKey), out var v) ? v : VerticalMethod.Auto,
            };
            Recompute();
        }

        /// <summary>
        /// Computes the calibration from the current points and options and raises <see cref="Changed"/>.
        /// </summary>
        private void Recompute()
        {
            Error = null;
            try
            {
                Result = points.Count == 0 ? null : SiteCalibration.Compute(points, Options);
            }
            catch (CalibrationException ex)
            {
                Result = null;
                Error = ex.Message;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
