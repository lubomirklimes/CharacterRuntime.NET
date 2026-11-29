using System.Numerics;

namespace CharacterRuntime.Acs;

/// <summary>Deterministic bounded ACS LZ encoder. Indexed rows and padding are ordinary input bytes.</summary>
/// <remarks>
/// All four distance classes, including the far class (4,673–1,053,247, length bias 2, lengths 3–4,097), verified against
/// Microsoft Agent 6.1. Matches are chosen by their actual encoded bit cost against literals (9 bits
/// each), not by length alone, with a one-step lazy evaluation for short matches. Search is bounded: a 2-byte hash chain over the near
/// window (64 candidates) and a 4-byte hash chain over the far window (32 far candidates, 256 chain steps), so the work per position is
/// bounded and never quadratic in the image size. Run prefixes stay k ≤ 11 (lengths
/// are capped), and the stream ends with the end marker, 1-padding and five 0xFF bytes (≥ 6 trailing 0xFF, the native requirement).
/// </remarks>
public static class AcsImageEncoder
{
    /// <summary>Largest near distance (classes 1–3).</summary>
    public const int NearWindow = 4672;
    /// <summary>Largest far distance (class 4: value 0…0xFFFFE; 0xFFFFF is the end marker).</summary>
    public const int FarWindow = 1_053_247;
    const int NearTries = 64, FarTries = 32, FarSteps = 256, LazyBelow = 64, MaxNearLength = 4096, MaxFarLength = 4097, LiteralBits = 9;

    public static byte[] Encode(byte[] source,int maxEncodedBytes=32*1024*1024,CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(source.Length>ImageCompression.MaxDecodedBytes)throw new AcsFormatException("compiler-limit","Indexed encoder input exceeds 16 MiB.");
        if(maxEncodedBytes<9)throw new AcsFormatException("compiler-limit","Encoded byte budget is too small for an ACS stream.");
        cancellation.ThrowIfCancellationRequested();
        int n=source.Length;
        var bits=new Output(maxEncodedBytes);
        var nearHeads=new int[65536];var nearPrevious=new int[NearWindow+1];Array.Fill(nearHeads,-1);Array.Fill(nearPrevious,-1);
        // The far chain only exists when the image is larger than the near window, so small images pay no far-search cost.
        bool far=n>NearWindow+3;
        var farHeads=far?new int[65536]:[];var farPrevious=far?new int[Math.Min(n,FarWindow+1)]:[];
        if(far){Array.Fill(farHeads,-1);Array.Fill(farPrevious,-1);}
        int Key2(int p)=>source[p]|source[p+1]<<8;
        int Key4(int p)=>(int)((uint)(source[p]|source[p+1]<<8|source[p+2]<<16|source[p+3]<<24)*2654435761u>>16);
        int inserted=0; // every position below this is in the hash chains (each position is inserted exactly once)
        void InsertBelow(int end)
        {
            for(;inserted<end;inserted++)
            {
                int p=inserted;
                if(p+1<n){int key=Key2(p);nearPrevious[p%nearPrevious.Length]=nearHeads[key];nearHeads[key]=p;}
                if(far&&p+3<n){int key=Key4(p);farPrevious[p%farPrevious.Length]=farHeads[key];farHeads[key]=p;}
            }
        }
        int Match(int candidate,int position,int maximum)
        {
            int count=0;while(count<maximum&&source[candidate+count]==source[position+count])count++;return count;
        }
        // The best match at `at` by encoded-bit gain over literals (gain ≤ 0: none). Candidates are positions already inserted.
        (int Gain,int Length,int Distance) Best(int at)
        {
            int bestLength=0,bestDistance=0,bestGain=0,remaining=n-at;
            void Consider(int distance,int length)
            {
                if(length<(distance>NearWindow?3:2))return;
                int gain=length*LiteralBits-Cost(distance,length);
                // Highest gain wins; ties prefer the shorter distance (cheaper or equal class), then the first found: deterministic.
                if(gain>bestGain||gain==bestGain&&gain>0&&distance<bestDistance){bestGain=gain;bestLength=length;bestDistance=distance;}
            }
            if(remaining>=2)
            {
                int candidate=nearHeads[Key2(at)],searched=0,maximum=Math.Min(MaxNearLength,remaining);
                while(candidate>=0&&at-candidate<=NearWindow&&searched++<NearTries)
                {
                    int length=Match(candidate,at,maximum);Consider(at-candidate,length);
                    if(length==maximum)break;
                    candidate=nearPrevious[candidate%nearPrevious.Length];
                }
            }
            if(far&&remaining>=4&&bestLength<MaxNearLength)
            {
                // Near entries of the far chain are skipped without counting as tries, bounded by FarSteps chain steps in total.
                int candidate=farHeads[Key4(at)],tries=0,steps=0,maximum=Math.Min(MaxFarLength,remaining);
                while(candidate>=0&&at-candidate<=FarWindow&&tries<FarTries&&steps++<FarSteps)
                {
                    int distance=at-candidate;
                    if(distance>NearWindow)
                    {
                        tries++;int length=Match(candidate,at,maximum);Consider(distance,length);
                        if(length==maximum)break;
                    }
                    candidate=farPrevious[candidate%farPrevious.Length];
                }
            }
            return (bestGain,bestLength,bestDistance);
        }
        int position=0;
        while(position<n)
        {
            cancellation.ThrowIfCancellationRequested();
            InsertBelow(position);
            var (bestGain,bestLength,bestDistance)=Best(position);
            // One-step lazy evaluation: a literal now pays off when the match at the next position gains more than the literal costs.
            if(bestGain>0&&bestLength<LazyBelow&&position+1<n)
            {
                InsertBelow(position+1);
                if(Best(position+1).Gain>bestGain+LiteralBits)bestGain=0;
            }
            if(bestGain<=0){bits.Put(0,1);bits.Put(source[position],8);position++;continue;}
            int bias=bestDistance>NearWindow?2:1;
            if(bestDistance<=64){bits.Put(1,2);bits.Put(bestDistance-1,6);}
            else if(bestDistance<=576){bits.Put(3,3);bits.Put(bestDistance-65,9);}
            else if(bestDistance<=NearWindow){bits.Put(7,4);bits.Put(bestDistance-577,12);}
            else {bits.Put(15,4);bits.Put(bestDistance-(NearWindow+1),20);}
            int value=bestLength-bias,k=BitOperations.Log2((uint)value);
            bits.Put((1<<k)-1,k);bits.Put(0,1);bits.Put(value-(1<<k),k);
            position+=bestLength;
        }
        bits.Put(0xffffff,24);return bits.Finish();
    }
    /// <summary>Encoded bits of a match token: flag and class prefix, distance bits, length (2k + 1 bits, k = ⌊log2(length − bias)⌋ ≤ 11).</summary>
    public static int Cost(int distance,int length)
    {
        if(distance<1||distance>FarWindow)throw new ArgumentOutOfRangeException(nameof(distance));
        int bias=distance>NearWindow?2:1,value=length-bias;
        if(value<1||value>4095)throw new ArgumentOutOfRangeException(nameof(length));
        int head=distance<=64?8:distance<=576?12:distance<=NearWindow?16:24;
        return head+2*BitOperations.Log2((uint)value)+1;
    }
    sealed class Output
    {
        readonly List<byte> bytes=[0];readonly int maximum;int current,used;
        public Output(int maximum)=>this.maximum=maximum;
        void Append(byte value) {if(bytes.Count>=maximum)throw new AcsFormatException("compiler-limit","Compressed image exceeds encoded byte budget.");bytes.Add(value);}
        public void Put(int value,int count)
        {
            for(int i=0;i<count;i++) {current|=((value>>i)&1)<<used;if(++used==8){Append((byte)current);current=used=0;}}
        }
        public byte[] Finish() {if(used>0)Put((1<<(8-used))-1,8-used);for(int i=0;i<5;i++)Append(255);return bytes.ToArray();}
    }
}
