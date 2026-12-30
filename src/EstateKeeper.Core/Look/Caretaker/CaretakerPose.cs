using System.Numerics;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>
/// How Caretaker stands at one moment. Points and lengths are in the model's own units: it's about nine of them tall, x goes
/// to the viewer's right, y away from the viewer and z up. Turns are in degrees.
/// </summary>
public readonly record struct CaretakerPose
{
    /// <summary>Initializes a new instance of the <see cref="CaretakerPose"/> struct: it stands and waits.</summary>
    public CaretakerPose()
    {
    }

    /// <summary>Gets where the free hand is.</summary>
    public Vector3 HandL { get; init; } = new(-2.45f, -0.65f, 0.95f);

    /// <summary>Gets where the free arm bends.</summary>
    public Vector3 ElbowL { get; init; } = new(-2.3f, -0.3f, 1.9f);

    /// <summary>Gets where the hand with the lantern is.</summary>
    public Vector3 HandR { get; init; } = new(3.55f, -1.45f, 3.3f);

    /// <summary>Gets where the arm with the lantern bends.</summary>
    public Vector3 ElbowR { get; init; } = new(2.5f, -0.6f, 2.35f);

    /// <summary>Gets where the eyes look: right and up.</summary>
    public Vector2 Look { get; init; }

    /// <summary>Gets how far the eyes are open, 0 to 1.</summary>
    public float Open { get; init; } = 1;

    /// <summary>Gets a value indicating whether the eyes are two happy arches.</summary>
    public bool Happy { get; init; }

    /// <summary>Gets how much the mouth smiles; below 0 it's worried.</summary>
    public float Smile { get; init; } = 1;

    /// <summary>Gets how wide the mouth is.</summary>
    public float Wide { get; init; } = 1;

    /// <summary>Gets how far the mouth is open while it speaks, 0 to 1.</summary>
    public float Say { get; init; }

    /// <summary>Gets how far the head leans to the side.</summary>
    public float Tilt { get; init; }

    /// <summary>Gets how far the head turns; below 0 to the viewer's left.</summary>
    public float Turn { get; init; }

    /// <summary>Gets how far the head nods.</summary>
    public float Nod { get; init; }

    /// <summary>Gets how far all of it turns; below 0 to the viewer's left.</summary>
    public float Spin { get; init; } = -10;

    /// <summary>Gets how high it is above the ground.</summary>
    public float Up { get; init; }

    /// <summary>Gets how far to the viewer's right it is from where it usually stands.</summary>
    public float Aside { get; init; }

    /// <summary>Gets how far the free hand has got hold of the roof's edge, 0 to 1. Without that it's where <see cref="HandL"/> says.</summary>
    public float Hold { get; init; }

    /// <summary>Gets how far the roof is tipped like a hat, 0 to 1.</summary>
    public float Hat { get; init; }

    /// <summary>Gets how tall it's stretched: 1 as it is, less is squashed.</summary>
    public float Stretch { get; init; } = 1;

    /// <summary>Gets how bright the lantern is: 1 as always.</summary>
    public float Light { get; init; } = 1;

    /// <summary>Gets how far the lantern swings.</summary>
    public float Swing { get; init; }

    /// <summary>Gets the pose between two: at 0 the first, at 1 the second. The eyes take the second's shape at once.</summary>
    public static CaretakerPose Between(in CaretakerPose from, in CaretakerPose to, float share, float quick)
    {
        float Mix(float a, float b) => a + ((b - a) * share);
        float Fast(float a, float b) => a + ((b - a) * quick);
        return new CaretakerPose
        {
            HandL = Vector3.Lerp(from.HandL, to.HandL, share),
            ElbowL = Vector3.Lerp(from.ElbowL, to.ElbowL, share),
            HandR = Vector3.Lerp(from.HandR, to.HandR, share),
            ElbowR = Vector3.Lerp(from.ElbowR, to.ElbowR, share),
            Look = Vector2.Lerp(from.Look, to.Look, share),
            Open = Fast(from.Open, to.Open),
            Happy = to.Happy,
            Smile = Mix(from.Smile, to.Smile),
            Wide = Mix(from.Wide, to.Wide),
            Say = Fast(from.Say, to.Say),
            Tilt = Mix(from.Tilt, to.Tilt),
            Turn = Mix(from.Turn, to.Turn),
            Nod = Mix(from.Nod, to.Nod),
            Spin = Mix(from.Spin, to.Spin),
            Up = Mix(from.Up, to.Up),
            Aside = Mix(from.Aside, to.Aside),
            Hold = Mix(from.Hold, to.Hold),
            Hat = Mix(from.Hat, to.Hat),
            Stretch = Fast(from.Stretch, to.Stretch),
            Light = Mix(from.Light, to.Light),
            Swing = Mix(from.Swing, to.Swing),
        };
    }
}
