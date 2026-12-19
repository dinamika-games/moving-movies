using MovingMovies.Core.Config;
using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Exercises;

/// <summary>
/// Decides whether a detection shows enough of a person to take part. Detections that fail
/// are ignored completely, as if nobody were there: no slice, no brightness of their own.
/// This also drops partial false positives (a head peeking in, a poster, a coat on a chair).
/// Nose and both shoulders are always enough: the neck can exercise (head left/right).
/// </summary>
public static class Visibility
{
    public static bool IsSufficient(PoseDetection pose, DetectionSettings s)
    {
        float min = s.KeypointScoreThreshold;
        bool Has(Kp kp) => pose[kp].Score >= min;

        // Head left/right needs only the nose and both shoulders: enough for neck exercises,
        // and still more than a head peeking in or a coat on a chair shows.
        if (Has(Kp.Nose) && Has(Kp.LeftShoulder) && Has(Kp.RightShoulder)) return true;

        int visible = pose.Keypoints.Count(k => k.Score >= min);
        if (visible < s.MinVisibleKeypoints) return false;

        // At least one exercise must be measurable from what is visible.
        bool anyShoulder = Has(Kp.LeftShoulder) || Has(Kp.RightShoulder);
        bool anyHip = Has(Kp.LeftHip) || Has(Kp.RightHip);
        bool arms = (Has(Kp.LeftWrist) && Has(Kp.RightWrist))
            || ((Has(Kp.LeftWrist) || Has(Kp.RightWrist)) && anyShoulder);
        bool legs = ((Has(Kp.LeftKnee) || Has(Kp.RightKnee)) && (anyHip || anyShoulder))
            || (Has(Kp.LeftKnee) && Has(Kp.LeftAnkle))
            || (Has(Kp.RightKnee) && Has(Kp.RightAnkle));
        return arms || legs;
    }
}
