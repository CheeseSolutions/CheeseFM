namespace LocalFM.App.Visuals;

/// <summary>A forward FFT of real input for one fixed power-of-two size, with its tables worked out once.
/// Not thread-safe only in the sense that the caller owns the output buffers; the tables are read-only.</summary>
public sealed class RealFft
{
    private readonly int[] _reverse;
    private readonly float[] _cos, _sin;

    public RealFft(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0) throw new ArgumentException("Size must be a power of two.", nameof(size));
        Size = size;
        int bits = int.TrailingZeroCount(size);
        _reverse = new int[size];
        for (int i = 0; i < size; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
            _reverse[i] = r;
        }
        _cos = new float[size / 2];
        _sin = new float[size / 2];
        for (int i = 0; i < size / 2; i++)
        {
            double a = -2 * Math.PI * i / size;
            _cos[i] = (float)Math.Cos(a);
            _sin[i] = (float)Math.Sin(a);
        }
    }

    public int Size { get; }

    /// <summary>Transforms <paramref name="input"/> (Size samples) into Size complex bins; only the first
    /// Size/2 + 1 are distinct.</summary>
    public void Forward(ReadOnlySpan<float> input, Span<float> re, Span<float> im)
    {
        int n = Size;
        for (int i = 0; i < n; i++) { re[_reverse[i]] = input[i]; im[i] = 0; }
        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len >> 1, step = n / len;
            for (int start = 0; start < n; start += len)
            {
                for (int k = 0, t = 0; k < half; k++, t += step)
                {
                    int a = start + k, b = a + half;
                    float wr = _cos[t], wi = _sin[t];
                    float xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                }
            }
        }
    }
}
