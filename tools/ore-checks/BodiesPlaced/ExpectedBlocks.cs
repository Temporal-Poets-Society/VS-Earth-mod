using EarthMap.Core;

/// <summary>How many blocks a deposit's tonnage asks for, worked out from its catalogue entry alone: nothing here calls
/// OreDepositPlan, whose answer is what is being checked.</summary>
static class ExpectedBlocks
{
    const double MetresPerDegree = 111_320;
    const int DepthSteps = 2000;

    public static double Of(OreDepositCatalog.Deposit d, double metresPerBlock, DepthCurve curve)
    {
        double cubicMetres = d.Mt * 1e6 / d.Density;
        // the world is stretched east-west away from the Equator, so a block there is narrower in real metres
        double blockArea = metresPerBlock * metresPerBlock * Math.Cos(d.Lat * Math.PI / 180);
        return cubicMetres / blockArea * BlocksPerMetre(d, curve);
    }

    /// <summary>Blocks per metre of depth, averaged over where the ore lies: deeper blocks are taller. A lens is an ellipsoid, with
    /// most of its ore near the middle; every other shape holds as much ore at one depth as at another.</summary>
    static double BlocksPerMetre(OreDepositCatalog.Deposit d, DepthCurve curve)
    {
        double height = (d.BaseM - d.TopM) / DepthSteps, sum = 0, weights = 0;
        for (int i = 0; i < DepthSteps; i++)
        {
            double top = d.TopM + i * height;
            double fromMiddle = 2 * (i + .5) / DepthSteps - 1;
            double weight = d.Shape == OreDepositCatalog.Shape.Lens ? 1 - fromMiddle * fromMiddle : 1;
            sum += weight * (curve.Blocks(top + height) - curve.Blocks(top)) / height;
            weights += weight;
        }
        return sum / weights;
    }
}
