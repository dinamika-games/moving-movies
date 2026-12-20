namespace MovingMovies.Ui.Views;

/// <summary>A pre-dimmed grayscale BGRA image for the feedback screen.</summary>
public sealed record DisplayFrame(int Width, int Height, byte[] Bgra, long Sequence);
