namespace WheelTuning;

// Distances are offsets from the purchased pose. Axle offsets and radius
// already refer to the fitted (100%) wheels, including any Tire Shop refit.
internal readonly record struct PreviewFit(WheelSettings Paid, WheelSettings Draft)
{
    internal bool Visible => Paid.IsValid && Draft.IsValid && Paid != Draft;
    internal float DiameterRatio => Draft.Diameter / Paid.Diameter;
    internal float WidthRatio => Draft.Width / Paid.Width;
    internal float Lateral(float fromAxleCenter) => fromAxleCenter * (Draft.Track - Paid.Track);
    internal float Longitudinal(float fromMidpoint) => fromMidpoint * (Draft.Wheelbase - Paid.Wheelbase);
    internal float WheelRise(float fittedRadius) => fittedRadius * (Draft.Diameter - Paid.Diameter);
    internal float BodyRise(float meanFittedRadius) => WheelRise(meanFittedRadius) + (Draft.Lift - Paid.Lift);
}
