// Copyright (c) 2026 Cyril Moron — EPL-2.0
using System.Reflection;
using UnityEngine;
using NUnit.Framework;

public class WakeMathTests
{
    const float RefSpeed = 0.5f;
    const float Eps = 1e-4f;

    [TestCase(0f, 0f)]
    [TestCase(0.25f, 0.5f)]
    [TestCase(0.5f, 1f)]
    [TestCase(5f, 1f)]
    public void SpeedFactorIsClamped(float speed, float expected)
    {
        Assert.AreEqual(expected, WakeMath.SpeedFactor(speed, RefSpeed), Eps);
    }

    [TestCase(0.35f, 0.995f, 0.11202682f)]
    [TestCase(0.52f, 0.995f, 0.16643984f)]
    public void FroudeNumberUsesMeasuredHullLength(
        float speed, float hullLength, float expected)
    {
        Assert.AreEqual(
            expected, WakeMath.FroudeNumber(speed, hullLength), Eps);
    }

    [TestCase(0.35f, 0.07845976f, 0.05230650f)]
    [TestCase(0.52f, 0.17318790f, 0.11545860f)]
    public void KelvinWavelengthsFollowDeepWaterDispersion(
        float speed, float transverse, float cusp)
    {
        Assert.AreEqual(
            transverse, WakeMath.TransverseWavelength(speed), Eps);
        Assert.AreEqual(cusp, WakeMath.CuspWavelength(speed), Eps);
    }

    [TestCase(0.35f, 0.01560907f)]
    [TestCase(0.52f, 0.03445464f)]
    [TestCase(0.80f, 0.04f)]
    public void WaveAmplitudeUsesGravityScaleAndHardCap(
        float speed, float expected)
    {
        Assert.AreEqual(
            expected, WakeMath.WaveAmplitude(speed, 1.25f, 0.04f), Eps);
    }

    [Test]
    public void KelvinFootprintContainsSixHullLengthsAndOuterArms()
    {
        Vector2 footprint = WakeMath.KelvinFootprint(0.995f, 6f, 0.25f);

        Assert.AreEqual(5.27678435f, footprint.x, Eps);
        Assert.AreEqual(6.21875f, footprint.y, Eps);
    }

    [TestCase(0f, 1f)]
    [TestCase(0.83556345f, 1f)]
    [TestCase(2.08890863f, 0.5f)]
    [TestCase(3.34225380f, 0f)]
    public void CurvatureFadesAFieldThatCannotFollowTheTurn(
        float yawRate, float expected)
    {
        Assert.AreEqual(
            expected,
            WakeMath.CurvatureFade(6f, yawRate, 0.35f, 0.04f),
            Eps);
    }

    [TestCase(0f, 0.25f, 0f)]
    [TestCase(0.02f, 0f, 1f)]
    [TestCase(0.25f, 0.25f, 0.6321206f)]
    public void SmoothingBlendIsFrameRateIndependent(
        float deltaTime, float timeConstant, float expected)
    {
        Assert.AreEqual(
            expected,
            WakeMath.SmoothingBlend(deltaTime, timeConstant),
            Eps);
    }

    [TestCase(0f, 0f)]
    [TestCase(0.25f, 0.25f)]
    [TestCase(0.5f, 1f)]
    [TestCase(5f, 1f)]
    public void WakeStrengthUsesQuadraticSpeedResponse(
        float speed, float expected)
    {
        Assert.AreEqual(
            expected, WakeMath.WakeStrength(speed, RefSpeed), Eps);
    }

    [TestCase(0f, 0.35f)]
    [TestCase(0.25f, 1.675f)]
    [TestCase(0.5f, 3f)]
    [TestCase(5f, 3f)]
    public void WakeLengthScalesWithSpeed(float speed, float expected)
    {
        Assert.AreEqual(
            expected,
            WakeMath.WakeLength(speed, RefSpeed, 0.35f, 3f),
            Eps);
    }

    [TestCase(0f, 0f)]
    [TestCase(0.1f, 0.25f)]
    [TestCase(0.8f, 0.5123f)]
    [TestCase(2f, 0.8f)]
    public void WakePeriodFollowsDeepWaterDispersion(
        float speed, float expected)
    {
        Assert.AreEqual(
            expected, WakeMath.WakePeriod(speed, 0.25f, 0.8f), Eps);
    }

    [TestCase(0f, 0.02f, 12.5f, 0f)]
    [TestCase(0.01f, 0.02f, 12.5f, 0.5f)]
    [TestCase(0.3f, 0.02f, 12.5f, 0f)]
    [TestCase(0.01f, 0f, 12.5f, 0f)]
    public void MotionSpeedRejectsInvalidAndTeleportSteps(
        float distance, float deltaTime, float maxSpeed, float expected)
    {
        Assert.AreEqual(
            expected,
            WakeMath.MotionSpeed(distance, deltaTime, maxSpeed),
            Eps);
    }

    [TestCase(0f, 5f, 1f)]
    [TestCase(2.5f, 5f, 0.5f)]
    [TestCase(5f, 5f, 0f)]
    [TestCase(10f, 5f, 0f)]
    public void FadeDecreasesOverLifetime(
        float age, float lifetime, float expected)
    {
        Assert.AreEqual(expected, WakeMath.Fade(age, lifetime), Eps);
    }

    [TestCase(2.5f, 0.2f, 0.5f)]
    [TestCase(2.5f, 0.4f, 1f)]
    [TestCase(2.5f, 1f, 1f)]
    public void FoamDimmerStaysWithinHdrpInputRange(
        float calibration, float strength, float expected)
    {
        Assert.AreEqual(
            expected, WakeMath.FoamDimmer(calibration, strength), Eps);
    }

    [Test]
    public void InvalidCalibrationDisablesWake()
    {
        Assert.AreEqual(0f, WakeMath.SpeedFactor(1f, 0f), Eps);
        Assert.AreEqual(0f, WakeMath.Fade(0f, 0f), Eps);
    }
}

public class ManualHelmDecisionTests
{
    static bool Decision(string name, params object[] args)
    {
        System.Type manualHelm =
            System.Type.GetType("ManualHelm, Assembly-CSharp");
        Assert.IsNotNull(manualHelm);
        MethodInfo method = manualHelm.GetMethod(
            name, BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(method);
        return (bool)method.Invoke(null, args);
    }

    [TestCase(0f, 0.35f, false)]
    [TestCase(0.35f, 0.35f, false)]
    [TestCase(0.36f, 0.35f, true)]
    public void CalibrationRequiresAControlStillHeld(
        float excursion, float trigger, bool expected)
    {
        Assert.AreEqual(
            expected,
            Decision("CalibrationCandidateIsHeld", excursion, trigger));
    }

    [TestCase(false, "", 1f, 1f, true)]
    [TestCase(true, "", 0f, 0f, false)]
    [TestCase(true, "axis", 0f, 1f, true)]
    [TestCase(true, "axis", 1f, 0f, true)]
    [TestCase(true, "axis", 1f, 1f, false)]
    public void DefaultBindingDistinguishesAbsentAndExplicitlyUnbound(
        bool saved, string path, float sign, float span, bool expected)
    {
        Assert.AreEqual(
            expected,
            Decision(
                "ShouldUseDefaultBinding", saved, path, sign, span));
    }
}

[TestFixture]
public class SailVisualMathTests
{
    const float Eps = 1e-4f;

    [Test]
    public void ApparentWindSubtractsBoatVelocity()
    {
        Assert.AreEqual(
            new Vector3(-0.5f, 0f, -3f),
            SailVisualMath.ApparentWind(
                new Vector3(0f, 0f, -3f),
                new Vector3(0.5f, 0f, 0f)));
    }

    [TestCase(3f, -1f, -1f)]
    [TestCase(-3f, 1f, 1f)]
    [TestCase(179f, -1f, -1f)]
    [TestCase(-179f, 1f, 1f)]
    [TestCase(60f, -1f, 1f)]
    [TestCase(-60f, 1f, -1f)]
    public void SailSideChangesOnlyAtStableAngles(
        float windAngle, float lastSide, float expected)
    {
        Assert.AreEqual(
            expected, SailVisualMath.StableSide(windAngle, lastSide));
    }

    [Test]
    public void CorrectlyTrimmedSailFills()
    {
        Vector2 state = SailVisualMath.Response(
            3f, 60f, SailVisualMath.OptimalSheet(60f));
        Assert.Greater(state.x, 0.95f);
        Assert.Less(state.y, Eps);
    }

    [TestCase(5f, 4f)]
    [TestCase(60f, 70f)]
    public void HeadToWindOrOverEasedSailLuffs(float angle, float sheet)
    {
        Vector2 state = SailVisualMath.Response(3f, angle, sheet);
        Assert.Less(state.x, 0.05f);
        Assert.Greater(state.y, 0.95f);
    }

    [Test]
    public void NoWindProducesNoDeformation()
    {
        Assert.AreEqual(Vector2.zero,
            SailVisualMath.Response(0f, 60f, 11f));
    }

    [Test]
    public void DownwindTrimStaysFilled()
    {
        Vector2 state = SailVisualMath.Response(3f, 180f, 80f);
        Assert.Greater(state.x, 0.95f);
        Assert.Less(state.y, Eps);
    }

    [Test]
    public void RippleWeightsStayBoundedByLuff()
    {
        for (int i = 0; i < 100; ++i)
        {
            Vector2 weights = SailVisualMath.RippleWeights(0.6f, i * 0.2f);
            Assert.That(weights.x, Is.InRange(0f, 0.6f));
            Assert.That(weights.y, Is.InRange(0f, 0.6f));
        }
    }
}
