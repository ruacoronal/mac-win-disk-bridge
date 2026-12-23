// A disk in memory with a volatile write cache, used by the safety tests. Pages that hold only zeros take no
// space, so volumes far beyond 4 GB are cheap. Nothing here touches a file on disk or a real device.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MacWinDiskBridge;

public class Pages
{
    public const int Size = 4096;
    public readonly Dictionary<long, byte[]> P = new Dictionary<long, byte[]>();
    public long Length;

    public Pages Copy()
    {
        var c = new Pages { Length = Length };
        foreach (var x in P) c.P[x.Key] = x.Value;      // pages are replaced, never changed in place
        return c;
    }

    public void Read(long pos, byte[] b, int n)
    {
        for (int i = 0; i < n; )
        {
            int off = (int)((pos + i) % Size), take = Math.Min(n - i, Size - off);
            byte[] p;
            if (P.TryGetValue((pos + i) / Size, out p)) Buffer.BlockCopy(p, off, b, i, take);
            else Array.Clear(b, i, take);
            i += take;
        }
    }

    public void Write(long pos, byte[] b, int at, int n)
    {
        for (int i = 0; i < n; )
        {
            long no = (pos + i) / Size;
            int off = (int)((pos + i) % Size), take = Math.Min(n - i, Size - off);
            byte[] p;
            p = P.TryGetValue(no, out p) ? (byte[])p.Clone() : new byte[Size];
            Buffer.BlockCopy(b, at + i, p, off, take);
            P[no] = p;
            i += take;
        }
    }

    /// <summary>Raw image, or the sparse format of sparse_make.py: "SPARSE01", length, then (offset, 4096 bytes) pages.</summary>
    public static Pages Load(string file)
    {
        var b = File.ReadAllBytes(file);
        var s = new Pages { Length = b.Length };
        if (b.Length > 16 && Encoding.ASCII.GetString(b, 0, 8) == "SPARSE01")
        {
            s.Length = BitConverter.ToInt64(b, 8);
            for (int i = 16; i < b.Length; i += 8 + Size) s.P[BitConverter.ToInt64(b, i) / Size] = b.Skip(i + 8).Take(Size).ToArray();
            return s;
        }
        for (long i = 0; i < b.Length; i += Size)
        {
            var p = new byte[Size];
            Buffer.BlockCopy(b, (int)i, p, 0, (int)Math.Min(Size, b.Length - i));
            if (p.Any(x => x != 0)) s.P[i / Size] = p;
        }
        return s;
    }

    public void Save(string file)
    {
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write(Encoding.ASCII.GetBytes("SPARSE01"));
            w.Write(Length);
            foreach (var x in P.OrderBy(x => x.Key)) { w.Write(x.Key * Size); w.Write(x.Value); }
        }
    }
}

public class PowerLoss : DiskAyrildiHatasi { }

public class FakeDisk : Kaynak
{
    /// <summary>What survives a power loss, and what the disk still holds only in its cache.</summary>
    public Pages Media;
    readonly List<KeyValuePair<long, byte[]>> cache = new List<KeyValuePair<long, byte[]>>();
    Pages view;

    public int Events, FailAt = int.MaxValue;
    public bool IgnoreFlush;            // the "mutant": pretends every flush worked
    public Random Loss = new Random(1);
    public int LossMode;                // 0 nothing of the cache survives, 1 everything, 2+ random sectors
    public bool Dead;
    int inside;
    /// <summary>How often a flush and another access ran at the same time: a FileStream does not survive that.</summary>
    public int Overlaps, FlushMs;
    public int CorruptWrites;           // so many of the next writes store one wrong bit
    /// <summary>Called when the disk is opened for writing; returns the disk that is now behind the same number.</summary>
    public Func<Pages> OnOpenForWriting;

    public FakeDisk(Pages p, int sector = 512)
    {
        Media = p.Copy();
        view = p.Copy();
        Ad = "fake";
        Boyut = p.Length;
        Sektor = sector;
    }

    /// <summary>Someone else changes the disk while the program has it open.</summary>
    public void ChangeBehind(long pos, byte[] b)
    {
        Media.Write(pos, b, 0, b.Length);
        view.Write(pos, b, 0, b.Length);
    }

    public byte[] Peek(long pos, int n) { var b = new byte[n]; view.Read(pos, b, n); return b; }

    void Step()
    {
        if (Dead) throw new DiskAyrildiHatasi();
        if (++Events < FailAt) return;
        Dead = true;
        foreach (var w in cache)
            for (int i = 0; i < w.Value.Length; i += Sektor)
                if (LossMode == 1 || LossMode > 1 && Loss.Next(2) == 0) Media.Write(w.Key + i, w.Value, i, Sektor);
        throw new PowerLoss();
    }

    protected override int HamOku(long konum, byte[] t, int n)
    {
        if (Dead) throw new DiskAyrildiHatasi();
        if (inside > 0) Interlocked.Increment(ref Overlaps);
        view.Read(konum, t, n);
        return n;
    }

    protected override void HamYazmayaAc(long bas, long boyut)
    {
        if (OnOpenForWriting == null) return;
        Media = OnOpenForWriting().Copy();
        view = Media.Copy();
    }

    protected override void HamYazmayiKapat() { }

    protected override void HamYaz(long konum, byte[] b, int n)
    {
        if (konum % Sektor != 0 || n % Sektor != 0) throw new InvalidOperationException("unaligned write");
        if (inside > 0) Interlocked.Increment(ref Overlaps);
        var d = b.Take(n).ToArray();
        if (CorruptWrites > 0) { CorruptWrites--; d[0] ^= 1; }
        cache.Add(new KeyValuePair<long, byte[]>(konum, d));    // the write that is cut off may survive in part
        Step();
        view.Write(konum, d, 0, n);
    }

    protected override void HamBosalt()
    {
        Interlocked.Increment(ref inside);
        if (FlushMs > 0) Thread.Sleep(FlushMs);
        Interlocked.Decrement(ref inside);
        Step();
        if (IgnoreFlush) return;
        foreach (var w in cache) Media.Write(w.Key, w.Value, 0, w.Value.Length);
        cache.Clear();
    }

    public override void Dispose() { }
}
