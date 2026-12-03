using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance.Fixtures.Script;

// Expectations written by hand from CharacterScript.md; floating-point values (bit patterns) computed with an independent exact
// reference (rational arithmetic; fdlibm 5.3 compiled from the netlib sources without contraction), never with a CharacterScript
// implementation. Statement positions are (line, ordinal) pairs resolved by ScriptSuite.StatementId.
public static partial class ScriptSuite
{
    /// <summary>S05: mathematical functions (fdlibm 5.3 vectors), rounding functions, Pi, Rnd and Randomize (CS §6.4, §11.4, §11.5).</summary>
    static void Mathematics()
    {
        Eval("S05-sin", "Sin bit-exact (fdlibm 5.3) at zeros, signed zeros, multiples of pi/2 and their neighbours, the 500000 limit", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 0
                RaiseEvent Dbl(Sin(x))
                x = -0.0
                RaiseEvent Dbl(Sin(x))
                x = 5e-324
                RaiseEvent Dbl(Sin(x))
                x = 1e-300
                RaiseEvent Dbl(Sin(x))
                x = 1e-08
                RaiseEvent Dbl(Sin(x))
                x = 0.5
                RaiseEvent Dbl(Sin(x))
                x = 1.0
                RaiseEvent Dbl(Sin(x))
                x = -1.0
                RaiseEvent Dbl(Sin(x))
                x = 2.0
                RaiseEvent Dbl(Sin(x))
                x = 3.0
                RaiseEvent Dbl(Sin(x))
                x = 10.0
                RaiseEvent Dbl(Sin(x))
                x = 100.0
                RaiseEvent Dbl(Sin(x))
                x = 100000.0
                RaiseEvent Dbl(Sin(x))
                x = 499999.0
                RaiseEvent Dbl(Sin(x))
                x = 500000.0
                RaiseEvent Dbl(Sin(x))
                x = -500000.0
                RaiseEvent Dbl(Sin(x))
                x = 1.5707963267948966
                RaiseEvent Dbl(Sin(x))
                x = 1.5707963267948968
                RaiseEvent Dbl(Sin(x))
                x = 1.5707963267948963
                RaiseEvent Dbl(Sin(x))
                x = 3.141592653589793
                RaiseEvent Dbl(Sin(x))
                x = 3.1415926535897936
                RaiseEvent Dbl(Sin(x))
                x = 3.1415926535897927
                RaiseEvent Dbl(Sin(x))
                x = 4.71238898038469
                RaiseEvent Dbl(Sin(x))
                x = 4.712388980384691
                RaiseEvent Dbl(Sin(x))
                x = 4.712388980384689
                RaiseEvent Dbl(Sin(x))
                x = 6.283185307179586
                RaiseEvent Dbl(Sin(x))
                x = 6.283185307179587
                RaiseEvent Dbl(Sin(x))
                x = 6.283185307179585
                RaiseEvent Dbl(Sin(x))
                x = 7.853981633974483
                RaiseEvent Dbl(Sin(x))
                x = 7.853981633974484
                RaiseEvent Dbl(Sin(x))
                x = 7.853981633974482
                RaiseEvent Dbl(Sin(x))
                x = 9.42477796076938
                RaiseEvent Dbl(Sin(x))
                x = 9.424777960769381
                RaiseEvent Dbl(Sin(x))
                x = 9.424777960769378
                RaiseEvent Dbl(Sin(x))
                x = 10.995574287564276
                RaiseEvent Dbl(Sin(x))
                x = 10.995574287564278
                RaiseEvent Dbl(Sin(x))
                x = 10.995574287564274
                RaiseEvent Dbl(Sin(x))
                x = 12.566370614359172
                RaiseEvent Dbl(Sin(x))
                x = 12.566370614359174
                RaiseEvent Dbl(Sin(x))
                x = 12.56637061435917
                RaiseEvent Dbl(Sin(x))
                x = 157.07963267948966
                RaiseEvent Dbl(Sin(x))
                x = 157.0796326794897
                RaiseEvent Dbl(Sin(x))
                x = 157.07963267948963
                RaiseEvent Dbl(Sin(x))
                x = 1570.7963267948967
                RaiseEvent Dbl(Sin(x))
                x = 1570.796326794897
                RaiseEvent Dbl(Sin(x))
                x = 1570.7963267948965
                RaiseEvent Dbl(Sin(x))
                x = 15709.534064275762
                RaiseEvent Dbl(Sin(x))
                x = 15709.534064275764
                RaiseEvent Dbl(Sin(x))
                x = 15709.53406427576
                RaiseEvent Dbl(Sin(x))
                x = 499998.60798575677
                RaiseEvent Dbl(Sin(x))
                x = 499998.6079857568
                RaiseEvent Dbl(Sin(x))
                x = 499998.6079857567
                RaiseEvent Dbl(Sin(x))
                x = 500000.00000000006
                x = Sin(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = -500000.00000000006
                x = Sin(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = 1000000.0
                x = Sin(x): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = 1e+300
                x = Sin(x): RaiseEvent Lng(Err.Number): Err.Clear '@e4
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("01a56e1fc2f8f359")), R("Dbl", D("3e45798ee2308c3a")), R("Dbl", D("3fdeaee8744b05f0")), R("Dbl", D("3feaed548f090cee")), R("Dbl", D("bfeaed548f090cee")), R("Dbl", D("3fed18f6ead1b446")), R("Dbl", D("3fc210386db6d55b")), R("Dbl", D("bfe1689ef5f34f52")), R("Dbl", D("bfe03425b78c4db8")), R("Dbl", D("3fa24daa9c527e96")), R("Dbl", D("3fed9290f8078e10")), R("Dbl", D("3fc6c32c3d5d59f3")), R("Dbl", D("bfc6c32c3d5d59f3")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ca1a62633145c07")), R("Dbl", D("bcb72cece675d1fd")), R("Dbl", D("3cc469898cc51702")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bcb1a62633145c07")), R("Dbl", D("3cc72cece675d1fd")), R("Dbl", D("bcd469898cc51702")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3cba79394c9e8a0a")), R("Dbl", D("bcd961b1acd85d7d")), R("Dbl", D("3ce34f272993d141")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bcc1a62633145c07")), R("Dbl", D("3cd72cece675d1fd")), R("Dbl", D("bce469898cc51702")), R("Dbl", D("3cd1b19140c0c0d5")), R("Dbl", D("3d208d8c8a060607")), R("Dbl", D("bd1ee4e6ebf3f3f3")), R("Dbl", D("3d32c3beb21e1e21")), R("Dbl", D("3d54b0efac878788")), R("Dbl", D("bd469e20a6f0f0ef")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 110, true), Er(5, 112, true), Er(5, 114, true), Er(5, 116, true)]);

        Eval("S05-cos", "Cos bit-exact (fdlibm 5.3) at zeros, multiples of pi/2 and their neighbours, the 500000 limit", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 0
                RaiseEvent Dbl(Cos(x))
                x = -0.0
                RaiseEvent Dbl(Cos(x))
                x = 5e-324
                RaiseEvent Dbl(Cos(x))
                x = 1e-300
                RaiseEvent Dbl(Cos(x))
                x = 1e-08
                RaiseEvent Dbl(Cos(x))
                x = 0.5
                RaiseEvent Dbl(Cos(x))
                x = 1.0
                RaiseEvent Dbl(Cos(x))
                x = -1.0
                RaiseEvent Dbl(Cos(x))
                x = 2.0
                RaiseEvent Dbl(Cos(x))
                x = 3.0
                RaiseEvent Dbl(Cos(x))
                x = 10.0
                RaiseEvent Dbl(Cos(x))
                x = 100.0
                RaiseEvent Dbl(Cos(x))
                x = 100000.0
                RaiseEvent Dbl(Cos(x))
                x = 499999.0
                RaiseEvent Dbl(Cos(x))
                x = 500000.0
                RaiseEvent Dbl(Cos(x))
                x = -500000.0
                RaiseEvent Dbl(Cos(x))
                x = 1.5707963267948966
                RaiseEvent Dbl(Cos(x))
                x = 1.5707963267948968
                RaiseEvent Dbl(Cos(x))
                x = 1.5707963267948963
                RaiseEvent Dbl(Cos(x))
                x = 3.141592653589793
                RaiseEvent Dbl(Cos(x))
                x = 3.1415926535897936
                RaiseEvent Dbl(Cos(x))
                x = 3.1415926535897927
                RaiseEvent Dbl(Cos(x))
                x = 4.71238898038469
                RaiseEvent Dbl(Cos(x))
                x = 4.712388980384691
                RaiseEvent Dbl(Cos(x))
                x = 4.712388980384689
                RaiseEvent Dbl(Cos(x))
                x = 6.283185307179586
                RaiseEvent Dbl(Cos(x))
                x = 6.283185307179587
                RaiseEvent Dbl(Cos(x))
                x = 6.283185307179585
                RaiseEvent Dbl(Cos(x))
                x = 7.853981633974483
                RaiseEvent Dbl(Cos(x))
                x = 7.853981633974484
                RaiseEvent Dbl(Cos(x))
                x = 7.853981633974482
                RaiseEvent Dbl(Cos(x))
                x = 9.42477796076938
                RaiseEvent Dbl(Cos(x))
                x = 9.424777960769381
                RaiseEvent Dbl(Cos(x))
                x = 9.424777960769378
                RaiseEvent Dbl(Cos(x))
                x = 10.995574287564276
                RaiseEvent Dbl(Cos(x))
                x = 10.995574287564278
                RaiseEvent Dbl(Cos(x))
                x = 10.995574287564274
                RaiseEvent Dbl(Cos(x))
                x = 12.566370614359172
                RaiseEvent Dbl(Cos(x))
                x = 12.566370614359174
                RaiseEvent Dbl(Cos(x))
                x = 12.56637061435917
                RaiseEvent Dbl(Cos(x))
                x = 157.07963267948966
                RaiseEvent Dbl(Cos(x))
                x = 157.0796326794897
                RaiseEvent Dbl(Cos(x))
                x = 157.07963267948963
                RaiseEvent Dbl(Cos(x))
                x = 1570.7963267948967
                RaiseEvent Dbl(Cos(x))
                x = 1570.796326794897
                RaiseEvent Dbl(Cos(x))
                x = 1570.7963267948965
                RaiseEvent Dbl(Cos(x))
                x = 15709.534064275762
                RaiseEvent Dbl(Cos(x))
                x = 15709.534064275764
                RaiseEvent Dbl(Cos(x))
                x = 15709.53406427576
                RaiseEvent Dbl(Cos(x))
                x = 499998.60798575677
                RaiseEvent Dbl(Cos(x))
                x = 499998.6079857568
                RaiseEvent Dbl(Cos(x))
                x = 499998.6079857567
                RaiseEvent Dbl(Cos(x))
                x = 500000.00000000006
                x = Cos(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = -500000.00000000006
                x = Cos(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = 1000000.0
                x = Cos(x): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = 1e+300
                x = Cos(x): RaiseEvent Lng(Err.Number): Err.Clear '@e4
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3fec1528065b7d50")), R("Dbl", D("3fe14a280fb5068c")), R("Dbl", D("3fe14a280fb5068c")), R("Dbl", D("bfdaa22657537205")), R("Dbl", D("bfefae04be85e5d2")), R("Dbl", D("bfead9ac890c6b1f")), R("Dbl", D("3feb981dbf665fdf")), R("Dbl", D("bfeffac3841b3da7")), R("Dbl", D("bfd8738481186876")), R("Dbl", D("bfef7d6d81d1c85d")), R("Dbl", D("bfef7d6d81d1c85d")), R("Dbl", D("3c91a62633145c07")), R("Dbl", D("bca72cece675d1fd")), R("Dbl", D("3cb469898cc51702")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bcaa79394c9e8a0a")), R("Dbl", D("3cc961b1acd85d7d")), R("Dbl", D("bcd34f272993d141")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3cb60fafbfd97309")), R("Dbl", D("bcc4f8282013467c")), R("Dbl", D("3cd583ebeff65cc2")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bcbee2c2d963a10c")), R("Dbl", D("3cd8474f49a717bd")), R("Dbl", D("bce3dc585b2c7422")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("bd6d44212d740d07")), R("Dbl", D("bd8751084b5d0342")), R("Dbl", D("3d715def6945f97d")), R("Dbl", D("bdb56a537e3a7f89")), R("Dbl", D("bdd55a94df8e9fe2")), R("Dbl", D("3dc54ad640e2c03c")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 110, true), Er(5, 112, true), Er(5, 114, true), Er(5, 116, true)]);

        Eval("S05-tan", "Tan bit-exact (fdlibm 5.3) next to its poles and at the 500000 limit; the largest |Tan| below the limit is finite (V-7)", ["CS §11.4", "CS §6.9", "CS §20.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 0
                RaiseEvent Dbl(Tan(x))
                x = -0.0
                RaiseEvent Dbl(Tan(x))
                x = 5e-324
                RaiseEvent Dbl(Tan(x))
                x = 1e-300
                RaiseEvent Dbl(Tan(x))
                x = 1e-08
                RaiseEvent Dbl(Tan(x))
                x = 0.5
                RaiseEvent Dbl(Tan(x))
                x = 1.0
                RaiseEvent Dbl(Tan(x))
                x = -1.0
                RaiseEvent Dbl(Tan(x))
                x = 2.0
                RaiseEvent Dbl(Tan(x))
                x = 3.0
                RaiseEvent Dbl(Tan(x))
                x = 10.0
                RaiseEvent Dbl(Tan(x))
                x = 100.0
                RaiseEvent Dbl(Tan(x))
                x = 100000.0
                RaiseEvent Dbl(Tan(x))
                x = 499999.0
                RaiseEvent Dbl(Tan(x))
                x = 500000.0
                RaiseEvent Dbl(Tan(x))
                x = -500000.0
                RaiseEvent Dbl(Tan(x))
                x = 1.5707963267948966
                RaiseEvent Dbl(Tan(x))
                x = 1.5707963267948968
                RaiseEvent Dbl(Tan(x))
                x = 1.5707963267948963
                RaiseEvent Dbl(Tan(x))
                x = 3.141592653589793
                RaiseEvent Dbl(Tan(x))
                x = 3.1415926535897936
                RaiseEvent Dbl(Tan(x))
                x = 3.1415926535897927
                RaiseEvent Dbl(Tan(x))
                x = 4.71238898038469
                RaiseEvent Dbl(Tan(x))
                x = 4.712388980384691
                RaiseEvent Dbl(Tan(x))
                x = 4.712388980384689
                RaiseEvent Dbl(Tan(x))
                x = 6.283185307179586
                RaiseEvent Dbl(Tan(x))
                x = 6.283185307179587
                RaiseEvent Dbl(Tan(x))
                x = 6.283185307179585
                RaiseEvent Dbl(Tan(x))
                x = 7.853981633974483
                RaiseEvent Dbl(Tan(x))
                x = 7.853981633974484
                RaiseEvent Dbl(Tan(x))
                x = 7.853981633974482
                RaiseEvent Dbl(Tan(x))
                x = 9.42477796076938
                RaiseEvent Dbl(Tan(x))
                x = 9.424777960769381
                RaiseEvent Dbl(Tan(x))
                x = 9.424777960769378
                RaiseEvent Dbl(Tan(x))
                x = 10.995574287564276
                RaiseEvent Dbl(Tan(x))
                x = 10.995574287564278
                RaiseEvent Dbl(Tan(x))
                x = 10.995574287564274
                RaiseEvent Dbl(Tan(x))
                x = 12.566370614359172
                RaiseEvent Dbl(Tan(x))
                x = 12.566370614359174
                RaiseEvent Dbl(Tan(x))
                x = 12.56637061435917
                RaiseEvent Dbl(Tan(x))
                x = 157.07963267948966
                RaiseEvent Dbl(Tan(x))
                x = 157.0796326794897
                RaiseEvent Dbl(Tan(x))
                x = 157.07963267948963
                RaiseEvent Dbl(Tan(x))
                x = 1570.7963267948967
                RaiseEvent Dbl(Tan(x))
                x = 1570.796326794897
                RaiseEvent Dbl(Tan(x))
                x = 1570.7963267948965
                RaiseEvent Dbl(Tan(x))
                x = 15709.534064275762
                RaiseEvent Dbl(Tan(x))
                x = 15709.534064275764
                RaiseEvent Dbl(Tan(x))
                x = 15709.53406427576
                RaiseEvent Dbl(Tan(x))
                x = 499998.60798575677
                RaiseEvent Dbl(Tan(x))
                x = 499998.6079857568
                RaiseEvent Dbl(Tan(x))
                x = 499998.6079857567
                RaiseEvent Dbl(Tan(x))
                x = 500000.00000000006
                x = Tan(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = -500000.00000000006
                x = Tan(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = 1000000.0
                x = Tan(x): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = 1e+300
                x = Tan(x): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                x = 45.553093477052
                RaiseEvent Dbl(Tan(x))
                x = -45.553093477052
                RaiseEvent Dbl(Tan(x))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("01a56e1fc2f8f359")), R("Dbl", D("3e45798ee2308c3a")), R("Dbl", D("3fe17b4f5bf3474a")), R("Dbl", D("3ff8eb245cbee3a6")), R("Dbl", D("bff8eb245cbee3a6")), R("Dbl", D("c0017af62e0950f8")), R("Dbl", D("bfc23ef71254b86f")), R("Dbl", D("3fe4bf5f34be3782")), R("Dbl", D("bfe2ca74d62b5d38")), R("Dbl", D("bfa250a9d503313d")), R("Dbl", D("c00359e706787c91")), R("Dbl", D("bfc7218e7465b38b")), R("Dbl", D("3fc7218e7465b38b")), R("Dbl", D("434d02967c31cdb5")), R("Dbl", D("c33617a15494767a")), R("Dbl", D("4329153d9443ed0b")), R("Dbl", D("bca1a62633145c07")), R("Dbl", D("3cb72cece675d1fd")), R("Dbl", D("bcc469898cc51702")), R("Dbl", D("4333570efd768923")), R("Dbl", D("c3142c0d64d5de51")), R("Dbl", D("430a8410087262e4")), R("Dbl", D("bcb1a62633145c07")), R("Dbl", D("3cc72cece675d1fd")), R("Dbl", D("bcd469898cc51702")), R("Dbl", D("432735453027d7c4")), R("Dbl", D("c3186aa4a3a127a4")), R("Dbl", D("4307cc080f895856")), R("Dbl", D("bcba79394c9e8a0a")), R("Dbl", D("3cd961b1acd85d7d")), R("Dbl", D("bce34f272993d141")), R("Dbl", D("432093c3b4aebeb1")), R("Dbl", D("c30516ac96142185")), R("Dbl", D("42f9c78eea78baa7")), R("Dbl", D("bcc1a62633145c07")), R("Dbl", D("3cd72cece675d1fd")), R("Dbl", D("bce469898cc51702")), R("Dbl", D("3cd1b19140c0c0d5")), R("Dbl", D("3d208d8c8a060607")), R("Dbl", D("bd1ee4e6ebf3f3f3")), R("Dbl", D("3d32c3beb21e1e21")), R("Dbl", D("3d54b0efac878788")), R("Dbl", D("bd469e20a6f0f0ef")), R("Dbl", D("c2717e9fc363e4e3")), R("Dbl", D("c255f56b41fec277")), R("Dbl", D("426d7b3738f357e8")), R("Dbl", D("c227e87938a2e6e9")), R("Dbl", D("c207fa19f7faf4da")), R("Dbl", D("42180bd4c9394f8c")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Dbl", D("c3b66b9ebc4850c6")), R("Dbl", D("43b66b9ebc4850c6"))],
            errors: [Er(5, 110, true), Er(5, 112, true), Er(5, 114, true), Er(5, 116, true)]);

        Eval("S05-atn", "Atn bit-exact (fdlibm 5.3)", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 0
                RaiseEvent Dbl(Atn(x))
                x = -0.0
                RaiseEvent Dbl(Atn(x))
                x = 5e-324
                RaiseEvent Dbl(Atn(x))
                x = 1e-10
                RaiseEvent Dbl(Atn(x))
                x = 0.4375
                RaiseEvent Dbl(Atn(x))
                x = 0.5
                RaiseEvent Dbl(Atn(x))
                x = 0.6875
                RaiseEvent Dbl(Atn(x))
                x = 1.0
                RaiseEvent Dbl(Atn(x))
                x = -1.0
                RaiseEvent Dbl(Atn(x))
                x = 1.1875
                RaiseEvent Dbl(Atn(x))
                x = 2.4375
                RaiseEvent Dbl(Atn(x))
                x = 3.0
                RaiseEvent Dbl(Atn(x))
                x = 10.0
                RaiseEvent Dbl(Atn(x))
                x = 1e+16
                RaiseEvent Dbl(Atn(x))
                x = 1e+300
                RaiseEvent Dbl(Atn(x))
                x = -1e+300
                RaiseEvent Dbl(Atn(x))
                x = 1.7976931348623157e+308
                RaiseEvent Dbl(Atn(x))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("3ddb7cdfd9d7bdbb")), R("Dbl", D("3fda64eec3cc23fd")), R("Dbl", D("3fddac670561bb4f")), R("Dbl", D("3fe345f01cce37bb")), R("Dbl", D("3fe921fb54442d18")), R("Dbl", D("bfe921fb54442d18")), R("Dbl", D("3febde70ed439fe7")), R("Dbl", D("3ff2e75728833a54")), R("Dbl", D("3ff3fc176b7a8560")), R("Dbl", D("3ff789bd2c160054")), R("Dbl", D("3ff921fb54442d18")), R("Dbl", D("3ff921fb54442d18")), R("Dbl", D("bff921fb54442d18")), R("Dbl", D("3ff921fb54442d18"))]);

        Eval("S05-log", "Log bit-exact (fdlibm 5.3) of subnormals, numbers near 1 and the largest Double; error 5 for x <= 0", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 5e-324
                RaiseEvent Dbl(Log(x))
                x = 1e-310
                RaiseEvent Dbl(Log(x))
                x = 2.2250738585072014e-308
                RaiseEvent Dbl(Log(x))
                x = 1e-300
                RaiseEvent Dbl(Log(x))
                x = 0.5
                RaiseEvent Dbl(Log(x))
                x = 0.9999999999999999
                RaiseEvent Dbl(Log(x))
                x = 1.0
                RaiseEvent Dbl(Log(x))
                x = 1.0000000000000002
                RaiseEvent Dbl(Log(x))
                x = 1.0000001
                RaiseEvent Dbl(Log(x))
                x = 2.0
                RaiseEvent Dbl(Log(x))
                x = 2.718281828459045
                RaiseEvent Dbl(Log(x))
                x = 10.0
                RaiseEvent Dbl(Log(x))
                x = 10000000000.0
                RaiseEvent Dbl(Log(x))
                x = 1.7976931348623157e+308
                RaiseEvent Dbl(Log(x))
                x = 0
                x = Log(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = -0.0
                x = Log(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = -1.0
                x = Log(x): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = -5e-324
                x = Log(x): RaiseEvent Lng(Err.Number): Err.Clear '@e4
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("c0874385446d71c3")), R("Dbl", D("c0864e69394d9508")), R("Dbl", D("c086232bdd7abcd2")), R("Dbl", D("c085963447f87fb5")), R("Dbl", D("bfe62e42fefa39ef")), R("Dbl", D("bca0000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("3cafffffffffffff")), R("Dbl", D("3e7ad7f2847b6492")), R("Dbl", D("3fe62e42fefa39ef")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("40026bb1bbb55516")), R("Dbl", D("4037069e2aa2aa5b")), R("Dbl", D("40862e42fefa39ef")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 34, true), Er(5, 36, true), Er(5, 38, true), Er(5, 40, true)]);

        Eval("S05-exp", "Exp bit-exact (fdlibm 5.3); overflow is error 6, underflow gives subnormals and zero", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 0
                RaiseEvent Dbl(Exp(x))
                x = -0.0
                RaiseEvent Dbl(Exp(x))
                x = 1e-300
                RaiseEvent Dbl(Exp(x))
                x = 1.0
                RaiseEvent Dbl(Exp(x))
                x = -1.0
                RaiseEvent Dbl(Exp(x))
                x = 0.5
                RaiseEvent Dbl(Exp(x))
                x = 2.0
                RaiseEvent Dbl(Exp(x))
                x = 10.0
                RaiseEvent Dbl(Exp(x))
                x = 100.0
                RaiseEvent Dbl(Exp(x))
                x = 709.0
                RaiseEvent Dbl(Exp(x))
                x = 709.782712893384
                RaiseEvent Dbl(Exp(x))
                x = 709.79
                x = Exp(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = 710.0
                x = Exp(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = -700.0
                RaiseEvent Dbl(Exp(x))
                x = -708.4
                RaiseEvent Dbl(Exp(x))
                x = -730.0
                RaiseEvent Dbl(Exp(x))
                x = -745.0
                RaiseEvent Dbl(Exp(x))
                x = -745.2
                RaiseEvent Dbl(Exp(x))
                x = -746.0
                RaiseEvent Dbl(Exp(x))
                x = -1000.0
                RaiseEvent Dbl(Exp(x))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("4005bf0a8b14576a")), R("Dbl", D("3fd78b56362cef38")), R("Dbl", D("3ffa61298e1e069c")), R("Dbl", D("401d8e64b8d4ddae")), R("Dbl", D("40d5829dcf950560")), R("Dbl", D("48f3494a9b171bf5")), R("Dbl", D("7fdd422d2be5dc9b")), R("Dbl", D("7fefffffffffff2a")), R("Lng", L(6)), R("Lng", L(6)), R("Dbl", D("00d14f2b0fb9307f")), R("Dbl", D("000ff15b469edf89")), R("Dbl", D("00000000001c7ea3")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000"))],
            errors: [Er(6, 28, true), Er(6, 30, true)]);

        Eval("S05-sqr", "Sqr is the correctly rounded IEEE square root; error 5 for negative arguments", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 0
                RaiseEvent Dbl(Sqr(x))
                x = -0.0
                RaiseEvent Dbl(Sqr(x))
                x = 5e-324
                RaiseEvent Dbl(Sqr(x))
                x = 1e-300
                RaiseEvent Dbl(Sqr(x))
                x = 0.25
                RaiseEvent Dbl(Sqr(x))
                x = 2.0
                RaiseEvent Dbl(Sqr(x))
                x = 3.0
                RaiseEvent Dbl(Sqr(x))
                x = 10000000000.0
                RaiseEvent Dbl(Sqr(x))
                x = 1.7976931348623157e+308
                RaiseEvent Dbl(Sqr(x))
                x = -1.0
                x = Sqr(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = -5e-324
                x = Sqr(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("1e60000000000000")), R("Dbl", D("20ca2fe76a3f9475")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("3ff6a09e667f3bcd")), R("Dbl", D("3ffbb67ae8584caa")), R("Dbl", D("40f86a0000000000")), R("Dbl", D("5fefffffffffffff")), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 24, true), Er(5, 26, true)]);

        Eval("S05-power", "a ^ b with the fdlibm 5.3 pow: exact integral powers (V-6), negative bases, zero bases, overflow and underflow", ["CS §6.4", "CS §11.4", "CS §20.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a As Double
                Dim b As Double
                Dim d As Double
                On Error Resume Next
                a = 2.0: b = 10.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = 15.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = 22.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = 23.0
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = 0.5
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = -1.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = -1.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = -2.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = 3.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = 2.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = -3.0
                RaiseEvent Dbl(a ^ b)
                a = -8.0: b = 0.3333333333333333
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                a = 0: b = 0
                RaiseEvent Dbl(a ^ b)
                a = 0: b = 2.0
                RaiseEvent Dbl(a ^ b)
                a = 0: b = -1.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                a = 5.0: b = 0
                RaiseEvent Dbl(a ^ b)
                a = -1.0: b = 1e+300
                RaiseEvent Dbl(a ^ b)
                a = 1.0: b = 1e+300
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = 1024.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                a = 2.0: b = 1023.0
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = -1074.0
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = -1075.0
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = -1080.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = 308.0
                RaiseEvent Dbl(a ^ b)
                a = 10.0: b = 309.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                a = -10.0: b = 309.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                a = 1.0000001: b = 10000000000.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                a = 0.5: b = 100000.0
                RaiseEvent Dbl(a ^ b)
                a = 3.0: b = 0.5
                RaiseEvent Dbl(a ^ b)
                a = 1.5: b = 2.5
                RaiseEvent Dbl(a ^ b)
                a = -0.5: b = -1.0
                RaiseEvent Dbl(a ^ b)
                a = 3.0: b = 33.0
                RaiseEvent Dbl(a ^ b)
                a = -7.0: b = 18.0
                RaiseEvent Dbl(a ^ b)
                a = -7.0: b = 17.0
                RaiseEvent Dbl(a ^ b)
                a = 999.0: b = 5.0
                RaiseEvent Dbl(a ^ b)
                a = 5.0: b = 22.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = -1074.0
                RaiseEvent Dbl(a ^ b)
                a = 0.5: b = 1074.0
                RaiseEvent Dbl(a ^ b)
                a = 0.125: b = -341.0
                RaiseEvent Dbl(a ^ b)
                a = -1000.0: b = 5.0
                RaiseEvent Dbl(a ^ b)
                RaiseEvent Dbl(2 ^ 3 ^ 2)
                RaiseEvent Dbl(-2 ^ 2)
                RaiseEvent Dbl(2 ^ -1)
                RaiseEvent Dbl(CSng(2) ^ CByte(3))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4090000000000000")), R("Dbl", D("430c6bf526340000")), R("Dbl", D("4480f0cf064dd592")), R("Dbl", D("44b52d02c7e14af6")), R("Dbl", D("3ff6a09e667f3bcd")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("3fb999999999999a")), R("Dbl", D("3f847ae147ae147b")), R("Dbl", D("c020000000000000")), R("Dbl", D("4010000000000000")), R("Dbl", D("bfc0000000000000")), R("Lng", L(5)), R("Dbl", D("3ff0000000000000")), R("Dbl", D("0000000000000000")), R("Lng", L(5)), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Lng", L(6)), R("Dbl", D("7fe0000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("7fe1ccf385ebc8a0")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Dbl", D("0000000000000000")), R("Dbl", D("3ffbb67ae8584caa")), R("Dbl", D("40060b9fd68a4554")), R("Dbl", D("c000000000000000")), R("Dbl", D("4333bfefa65abb83")), R("Dbl", D("43172422583416c4")), R("Dbl", D("c2ea727064cdd0e0")), R("Dbl", D("430c47a688048838")), R("Dbl", D("4320f0cf064dd592")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000001")), R("Dbl", D("7fe0000000000000")), R("Dbl", D("c30c6bf526340000")), R("Dbl", D("4050000000000000")), R("Dbl", D("c010000000000000")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("4020000000000000"))],
            errors: [Er(5, 30, true), Er(5, 36, true), Er(6, 44, true), Er(6, 56, true), Er(6, 58, true), Er(6, 60, true)]);

        Eval("S05-rounding-functions", "Abs, Sgn, Int, Fix and Round on negatives and halves keep the argument's type", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As Single
                Dim d As Double
                RaiseEvent Intg(Abs(-5))
                RaiseEvent Byt(Abs(CByte(5)))
                RaiseEvent Dbl(Abs(-2.5))
                RaiseEvent Sngl(Abs(CSng(-0.1)))
                RaiseEvent Lng(Abs(-2147483647))
                RaiseEvent Intg(Sgn(-0.5))
                RaiseEvent Intg(Sgn(0))
                RaiseEvent Intg(Sgn(CSng(3)))
                RaiseEvent Intg(Sgn(-2147483648))
                RaiseEvent Dbl(Int(-99.8))
                RaiseEvent Dbl(Fix(-99.8))
                RaiseEvent Dbl(Int(99.8))
                RaiseEvent Dbl(Fix(99.8))
                RaiseEvent Dbl(Int(-0.5))
                RaiseEvent Sngl(Int(CSng(-1.5)))
                RaiseEvent Sngl(Fix(CSng(-1.5)))
                RaiseEvent Intg(Int(-7))
                RaiseEvent Lng(Fix(CLng(-7)))
                RaiseEvent Dbl(Int(4503599627370495.5))
                RaiseEvent Dbl(Round(2.5))
                RaiseEvent Dbl(Round(3.5))
                RaiseEvent Dbl(Round(-2.5))
                RaiseEvent Dbl(Round(0.125, 2))
                RaiseEvent Dbl(Round(2.675, 2))
                RaiseEvent Dbl(Round(0.135, 2))
                RaiseEvent Dbl(Round(1.005, 2))
                RaiseEvent Txt(CStr(Round(-0.5)))
                RaiseEvent Sngl(Round(CSng(2.5)))
                RaiseEvent Sngl(Round(CSng(0.125), 2))
                RaiseEvent Sngl(Round(CSng(1.15), 1))
                RaiseEvent Intg(Round(7))
                RaiseEvent Lng(Round(CLng(7), 3))
                RaiseEvent Dbl(Round(123.456, 15))
                RaiseEvent Dbl(Round(1E+300, 15))
                RaiseEvent Dbl(Pi)
                RaiseEvent Txt(CStr(Pi))
                RaiseEvent Bool(Pi = 3.141592653589793)
                RaiseEvent Bool(Sqr(2) * Sqr(2) = 2)
                On Error Resume Next
                d = 1
                d = Round(d, 16): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                d = Round(d, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                s = 1
                s = Round(s, 16): RaiseEvent Lng(Err.Number): Err.Clear '@e3
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(5)), R("Byt", B(5)), R("Dbl", D("4004000000000000")), R("Sngl", Sg("3dcccccd")), R("Lng", L(2147483647)), R("Intg", I(-1)), R("Intg", I(0)), R("Intg", I(1)), R("Intg", I(-1)), R("Dbl", D("c059000000000000")), R("Dbl", D("c058c00000000000")), R("Dbl", D("4058c00000000000")), R("Dbl", D("4058c00000000000")), R("Dbl", D("bff0000000000000")), R("Sngl", Sg("c0000000")), R("Sngl", Sg("bf800000")), R("Intg", I(-7)), R("Lng", L(-7)), R("Dbl", D("432ffffffffffffe")), R("Dbl", D("4000000000000000")), R("Dbl", D("4010000000000000")), R("Dbl", D("c000000000000000")), R("Dbl", D("3fbeb851eb851eb8")), R("Dbl", D("40055c28f5c28f5c")), R("Dbl", D("3fc1eb851eb851ec")), R("Dbl", D("3ff0000000000000")), R("Txt", S("0")), R("Sngl", Sg("40000000")), R("Sngl", Sg("3df5c28f")), R("Sngl", Sg("3f8ccccd")), R("Intg", I(7)), R("Lng", L(7)), R("Dbl", D("405edd2f1a9fbe77")), R("Dbl", D("7e37e43c8800759c")), R("Dbl", D("400921fb54442d18")), R("Txt", S("3.14159265358979")), R("Bool", T(true)), R("Bool", T(false)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5))],
            errors: [Er(5, 45, true), Er(5, 46, true), Er(5, 48, true)]);

        Eval("S05-boundary-control-flow", "Conditions and loop counts that depend on the last bit of class-2 results (no tolerance)", ["CS §6.9", "CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                Dim n As Long
                If Sin(Pi) > 0 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Cos(Pi / 2) > 0 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Tan(Pi / 4) < 1 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Exp(Log(10)) = 10 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If 10 ^ -1 = 0.1 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Atn(1) * 4 = Pi Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Sin(Pi / 6) = 0.5 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Cos(Pi / 3) < 0.5 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Log(Exp(1)) = 1 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                If Sqr(0.5) * Sqr(2) = 1 Then
                    RaiseEvent Txt("yes")
                Else
                    RaiseEvent Txt("no")
                End If
                x = 3.14159265358979
                n = 0
                Do While Sin(x) > 0
                    x = x + 2 ^ -51
                    n = n + 1
                Loop
                RaiseEvent Lng(n)
                RaiseEvent Dbl(x)
                For n = 1 To 8
                    Select Case Sin(n * Pi)
                    Case Is > 0
                        RaiseEvent Lng(1)
                    Case 0
                        RaiseEvent Lng(0)
                    Case Else
                        RaiseEvent Lng(-1)
                    End Select
                Next
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("yes")), R("Txt", S("yes")), R("Txt", S("yes")), R("Txt", S("no")), R("Txt", S("yes")), R("Txt", S("yes")), R("Txt", S("no")), R("Txt", S("no")), R("Txt", S("yes")), R("Txt", S("no")), R("Lng", L(8)), R("Dbl", D("400921fb54442d19")), R("Lng", L(1)), R("Lng", L(-1)), R("Lng", L(1)), R("Lng", L(-1)), R("Lng", L(1)), R("Lng", L(-1)), R("Lng", L(1)), R("Lng", L(-1))]);

        Eval("S05-rnd-default-seed", "Rnd draws (u >> 8) / 2^24 from the instance generator seeded with the default seed 0", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd())
                RaiseEvent Sngl(Rnd())
                RaiseEvent Sngl(Rnd())
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("3f5ec904")), R("Sngl", Sg("3f1a089d")), R("Sngl", Sg("3f2b77d3")), R("Sngl", Sg("3f43e164")), R("Sngl", Sg("3eb92b50")), R("Sngl", Sg("3ec1bd40"))]);

        Eval("S05-rnd-seeded", "The host's instance seed selects the sequence", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("3f09f4be")), R("Sngl", Sg("3f14e95a")), R("Sngl", Sg("3ef50526")), R("Sngl", Sg("3f70f3cc"))],
            seed: 12345);

        Eval("S05-randomize", "Randomize n restarts the sequence of seed CLng(n) (64-bit two's complement); Randomize alone restarts the instance seed", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Sngl(Rnd)
                Randomize 7
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
                Call Randomize(7)
                RaiseEvent Sngl(Rnd)
                Randomize -1
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
                Randomize 2.5
                RaiseEvent Sngl(Rnd)
                Randomize
                RaiseEvent Sngl(Rnd)
                RaiseEvent Sngl(Rnd)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("3ed4be80")), R("Sngl", Sg("3ed6b51c")), R("Sngl", Sg("3eb94a42")), R("Sngl", Sg("3ed6b51c")), R("Sngl", Sg("3de3c7b8")), R("Sngl", Sg("3f14a766")), R("Sngl", Sg("3e81780e")), R("Sngl", Sg("3ed4be80")), R("Sngl", Sg("3e2645c4"))],
            seed: 99);

        Eval("S05-rnd-dice", "Int(Rnd * 6) + 1 (Single arithmetic) in statement order", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim k As Integer
                For k = 1 To 10
                    RaiseEvent Intg(Int(Rnd * 6) + 1)
                Next
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(5)), R("Intg", I(1)), R("Intg", I(5)), R("Intg", I(1)), R("Intg", I(5)), R("Intg", I(1)), R("Intg", I(6)), R("Intg", I(2)), R("Intg", I(3)), R("Intg", I(3))],
            seed: 5);

        Eval("S05-rnd-evaluation-order", "Draws happen left to right inside one expression", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Txt(CStr(Rnd) & "|" & CStr(Rnd) & "|" & CStr(Rnd))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Txt", S("0.4739692|0.7341349|0.6818399"))],
            seed: 3);

        Eval("S05-abs", "Abs keeps the argument's type; the minimum Integer and Long overflow; Single and Double clear the sign", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim i As Integer
                Dim l As Long
                Dim d As Double
                On Error Resume Next
                i = -32768: l = -2147483647 - 1
                RaiseEvent Byt(Abs(CByte(200)))
                RaiseEvent Intg(Abs(CInt(-32767)))
                RaiseEvent Lng(Abs(CLng(-32768)))
                RaiseEvent Sngl(Abs(CSng(-1.5)))
                RaiseEvent Dbl(Abs(-1E+308))
                RaiseEvent Dbl(Abs(-5E-324))
                RaiseEvent Sngl(Abs(CSng(-1E-45)))
                i = Abs(i): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                l = Abs(l): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                d = Abs(i): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                RaiseEvent Dbl(Abs(CDbl(i)))
                RaiseEvent Lng(Abs(l + 1))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(200)), R("Intg", I(32767)), R("Lng", L(32768)), R("Sngl", Sg("3fc00000")), R("Dbl", D("7fe1ccf385ebc8a0")), R("Dbl", D("0000000000000001")), R("Sngl", Sg("00000001")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Dbl", D("40e0000000000000")), R("Lng", L(2147483647))],
            errors: [Er(6, 15, true), Er(6, 16, true), Er(6, 17, true)]);

        Eval("S05-sgn", "Sgn returns an Integer -1, 0 or 1 for every numeric type, including subnormals and -0", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                d = 0
                d = -d
                RaiseEvent Intg(Sgn(CByte(0)))
                RaiseEvent Intg(Sgn(CByte(200)))
                RaiseEvent Intg(Sgn(CInt(-5)))
                RaiseEvent Intg(Sgn(-2147483647 - 1))
                RaiseEvent Intg(Sgn(CSng(-1E-45)))
                RaiseEvent Intg(Sgn(5E-324))
                RaiseEvent Intg(Sgn(d))
                RaiseEvent Intg(Sgn(-1E+308))
                RaiseEvent Lng(Sgn(1E+308) * 40000)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(0)), R("Intg", I(1)), R("Intg", I(-1)), R("Intg", I(-1)), R("Intg", I(-1)), R("Intg", I(1)), R("Intg", I(0)), R("Intg", I(-1)), R("Lng", L(40000))]);

        Eval("S05-int-fix", "Int rounds toward minus infinity and Fix toward zero for every type; zero results keep the sign of x", ["CS §11.4", "CS §6.3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                RaiseEvent Byt(Int(CByte(7)))
                RaiseEvent Intg(Fix(CInt(-32768)))
                RaiseEvent Lng(Int(-2147483647 - 1))
                RaiseEvent Sngl(Int(CSng(-2.5)))
                RaiseEvent Sngl(Fix(CSng(-2.5)))
                RaiseEvent Sngl(Int(CSng(2.5)))
                RaiseEvent Sngl(Fix(CSng(1E-45)))
                RaiseEvent Sngl(Fix(CSng(-1E-45)))
                RaiseEvent Sngl(Int(CSng(-1E-45)))
                RaiseEvent Dbl(Int(-1E-300))
                RaiseEvent Dbl(Fix(-1E-300))
                RaiseEvent Dbl(Int(1E-300))
                RaiseEvent Dbl(Int(1E+300))
                RaiseEvent Dbl(Fix(-1E+300))
                RaiseEvent Dbl(Int(-4503599627370495.5))
                RaiseEvent Dbl(Fix(-4503599627370495.5))
                RaiseEvent Dbl(Int(-0.5))
                RaiseEvent Dbl(Fix(0.9999999999999999))
                RaiseEvent Dbl(Int(-0.9999999999999999))
                RaiseEvent Dbl(Int(2.5) + Fix(-2.5))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Byt", B(7)), R("Intg", I(-32768)), R("Lng", L(-2147483648)), R("Sngl", Sg("c0400000")), R("Sngl", Sg("c0000000")), R("Sngl", Sg("40000000")), R("Sngl", Sg("00000000")), R("Sngl", Sg("80000000")), R("Sngl", Sg("bf800000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("7e37e43c8800759c")), R("Dbl", D("fe37e43c8800759c")), R("Dbl", D("c330000000000000")), R("Dbl", D("c32ffffffffffffe")), R("Dbl", D("bff0000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("bff0000000000000")), R("Dbl", D("0000000000000000"))]);

        Eval("S05-round-double", "Round of Doubles: the exact binary value times 10^digits rounded half to even, then the nearest Double", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim d As Double
                d = 1
                On Error Resume Next
                RaiseEvent Dbl(Round(0.5, 0))
                RaiseEvent Dbl(Round(1.5, 0))
                RaiseEvent Dbl(Round(2.5, 0))
                RaiseEvent Dbl(Round(-1.5, 0))
                RaiseEvent Dbl(Round(-2.5, 0))
                RaiseEvent Dbl(Round(0.15, 1))
                RaiseEvent Dbl(Round(0.25, 1))
                RaiseEvent Dbl(Round(0.35, 1))
                RaiseEvent Dbl(Round(0.45, 1))
                RaiseEvent Dbl(Round(-2.675, 2))
                RaiseEvent Dbl(Round(1234.5678, 2))
                RaiseEvent Dbl(Round(1E-20, 15))
                RaiseEvent Dbl(Round(-1E-20, 15))
                RaiseEvent Dbl(Round(0.12345678901234568, 15))
                RaiseEvent Dbl(Round(5E-06, 5))
                RaiseEvent Dbl(Round(5E-06, 5))
                RaiseEvent Dbl(Round(4503599627370495.5, 0))
                RaiseEvent Dbl(Round(1.7976931348623157E+308, 0))
                RaiseEvent Dbl(Round(1.7976931348623157E+308, 15))
                RaiseEvent Dbl(Round(5E-324, 15))
                RaiseEvent Dbl(Round(12345.6789, 0))
                d = Round(d, 16): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                d = Round(d, -1): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Dbl(Round(2.5, 1.5))
                RaiseEvent Dbl(Round(0.125, 2.5))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("4000000000000000")), R("Dbl", D("4000000000000000")), R("Dbl", D("c000000000000000")), R("Dbl", D("c000000000000000")), R("Dbl", D("3fb999999999999a")), R("Dbl", D("3fc999999999999a")), R("Dbl", D("3fd3333333333333")), R("Dbl", D("3fe0000000000000")), R("Dbl", D("c0055c28f5c28f5c")), R("Dbl", D("40934a47ae147ae1")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("3fbf9add3746f676")), R("Dbl", D("3ee4f8b588e368f1")), R("Dbl", D("3ee4f8b588e368f1")), R("Dbl", D("4330000000000000")), R("Dbl", D("7fefffffffffffff")), R("Dbl", D("7fefffffffffffff")), R("Dbl", D("0000000000000000")), R("Dbl", D("40c81d0000000000")), R("Lng", L(5)), R("Lng", L(5)), R("Dbl", D("4004000000000000")), R("Dbl", D("3fbeb851eb851eb8"))],
            errors: [Er(5, 27, true), Er(5, 28, true)]);

        Eval("S05-round-single", "Round of Singles works on the exact binary32 value and returns the nearest Single", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim s As Single
                RaiseEvent Sngl(Round(CSng(0.5), 0))
                RaiseEvent Sngl(Round(CSng(1.5), 0))
                RaiseEvent Sngl(Round(CSng(2.5), 0))
                RaiseEvent Sngl(Round(CSng(-2.5), 0))
                RaiseEvent Sngl(Round(CSng(8388607.5), 0))
                RaiseEvent Sngl(Round(CSng(0.15), 1))
                RaiseEvent Sngl(Round(CSng(0.125), 2))
                RaiseEvent Sngl(Round(CSng(1.005), 2))
                RaiseEvent Sngl(Round(CSng(0.35), 1))
                RaiseEvent Sngl(Round(CSng(-0.45), 1))
                RaiseEvent Sngl(Round(CSng(123.456), 3))
                RaiseEvent Sngl(Round(CSng(3.4E+38), 0))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("00000000")), R("Sngl", Sg("40000000")), R("Sngl", Sg("40000000")), R("Sngl", Sg("c0000000")), R("Sngl", Sg("4b000000")), R("Sngl", Sg("3e4ccccd")), R("Sngl", Sg("3df5c28f")), R("Sngl", Sg("3f800000")), R("Sngl", Sg("3e99999a")), R("Sngl", Sg("becccccd")), R("Sngl", Sg("42f6e979")), R("Sngl", Sg("7f7fc99e"))]);

        Eval("S05-power-domain", "The cases of CS §6.4 decided before the algorithm: b = 0, zero bases, negative bases with non-integral exponents; overflow and underflow", ["CS §6.4", "CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim a As Double
                Dim b As Double
                Dim d As Double
                On Error Resume Next
                a = -8.0: b = 0.3333333333333333
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e1
                a = -8.0: b = 0.5
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e2
                a = -1.0: b = 0.5
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e3
                a = 0: b = -1.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e4
                a = 0: b = -0.5
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e5
                a = -0.0: b = -1.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e6
                a = -0.0: b = -2.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e7
                a = 0: b = 0
                RaiseEvent Dbl(a ^ b)
                a = -0.0: b = 0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = 0
                RaiseEvent Dbl(a ^ b)
                a = 1E+308: b = 0
                RaiseEvent Dbl(a ^ b)
                a = 0: b = 3.0
                RaiseEvent Dbl(a ^ b)
                a = -0.0: b = 3.0
                RaiseEvent Dbl(a ^ b)
                a = -0.0: b = 2.0
                RaiseEvent Dbl(a ^ b)
                a = -0.0: b = 0.5
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = 3.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = -1.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = -1075.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = -1076.0
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = 1025.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e8
                a = -2.0: b = 1024.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e9
                a = 2.0: b = 1024.0
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e10
                a = 2.0: b = -1075.0
                RaiseEvent Dbl(a ^ b)
                a = 2.0: b = -1074.0
                RaiseEvent Dbl(a ^ b)
                a = -1.0: b = 1E+20
                RaiseEvent Dbl(a ^ b)
                a = -1.0: b = 1.0000000000000007E+20
                RaiseEvent Dbl(a ^ b)
                a = -2.0: b = 1E+20
                d = a ^ b: RaiseEvent Lng(Err.Number): Err.Clear '@e11
                a = -0.5: b = 1E+20
                RaiseEvent Dbl(a ^ b)
                a = 1.5: b = -10000000000.0
                RaiseEvent Dbl(a ^ b)
                a = -1E-300: b = 3.0
                RaiseEvent Dbl(a ^ b)
                RaiseEvent Dbl(CByte(2) ^ CInt(10))
                RaiseEvent Dbl(CSng(0.5) ^ 2)
                RaiseEvent Dbl(2 ^ CSng(0.5))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("c020000000000000")), R("Dbl", D("bfe0000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("0000000000000000")), R("Lng", L(6)), R("Lng", L(6)), R("Lng", L(6)), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3ff0000000000000")), R("Lng", L(6)), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000000")), R("Dbl", D("8000000000000000")), R("Dbl", D("4090000000000000")), R("Dbl", D("3fd0000000000000")), R("Dbl", D("3ff6a09e667f3bcd"))],
            errors: [Er(5, 8, true), Er(5, 10, true), Er(5, 12, true), Er(5, 14, true), Er(5, 16, true), Er(5, 18, true), Er(5, 20, true), Er(6, 46, true), Er(6, 48, true), Er(6, 50, true), Er(6, 60, true)]);

        Eval("S05-exp-threshold", "Exp at the overflow threshold of CS §11.4 (bits 40862E42FEFA39EF) and one ulp above; the subnormal end", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 709.782712893384
                RaiseEvent Dbl(Exp(x))
                x = 709.7827128933841
                x = Exp(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = 709.7827128933839
                RaiseEvent Dbl(Exp(x))
                x = -745.1332191019411
                RaiseEvent Dbl(Exp(x))
                x = -745.1332191019412
                RaiseEvent Dbl(Exp(x))
                x = -744.4400719213812
                RaiseEvent Dbl(Exp(x))
                x = 1.0
                RaiseEvent Dbl(Exp(x))
                x = -0.0
                RaiseEvent Dbl(Exp(x))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("7fefffffffffff2a")), R("Lng", L(6)), R("Dbl", D("7feffffffffffb2a")), R("Dbl", D("0000000000000001")), R("Dbl", D("0000000000000000")), R("Dbl", D("0000000000000001")), R("Dbl", D("4005bf0a8b14576a")), R("Dbl", D("3ff0000000000000"))],
            errors: [Er(6, 8, true)]);

        Eval("S05-trig-limit", "Sin, Cos and Tan accept |x| <= 500,000 exactly; the next Double beyond is error 5; Tan next to 29*pi/2", ["CS §11.4", "CS §20.2"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                x = 500000.0
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = -500000.0
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = 500000.00000000006
                x = Sin(x): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = Cos(x): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = Tan(x): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = -500000.00000000006
                x = Sin(x): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                x = Cos(x): RaiseEvent Lng(Err.Number): Err.Clear '@e5
                x = Tan(x): RaiseEvent Lng(Err.Number): Err.Clear '@e6
                x = 499999.99999999994
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = 45.553093477052
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = 45.55309347705201
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = 45.553093477051995
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = 45.553093477052016
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
                x = 45.55309347705199
                RaiseEvent Dbl(Sin(x))
                RaiseEvent Dbl(Cos(x))
                RaiseEvent Dbl(Tan(x))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3fc6c32c3d5d59f3")), R("Dbl", D("bfef7d6d81d1c85d")), R("Dbl", D("bfc7218e7465b38b")), R("Dbl", D("bfc6c32c3d5d59f3")), R("Dbl", D("bfef7d6d81d1c85d")), R("Dbl", D("3fc7218e7465b38b")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Dbl", D("3fc6c32c3d7cd760")), R("Dbl", D("bfef7d6d81d05c2b")), R("Dbl", D("bfc7218e7486bf11")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("bc26d61b58c99c43")), R("Dbl", D("c3b66b9ebc4850c6")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("bd00005b586d6326")), R("Dbl", D("c2dfff49533821fb")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3cffff494f2539b3")), R("Dbl", D("42e0005b5a76ee8d")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("bd10002dac36b193")), R("Dbl", D("c2cfffa4a89759d4")), R("Dbl", D("3ff0000000000000")), R("Dbl", D("3d0fffa4a7929cda")), R("Dbl", D("42d0002dacb912f9"))],
            errors: [Er(5, 14, true), Er(5, 15, true), Er(5, 16, true), Er(5, 18, true), Er(5, 19, true), Er(5, 20, true)]);

        Eval("S05-log-domain", "Log: x <= 0 (including -0) is error 5; arguments of other numeric types convert exactly", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                RaiseEvent Dbl(Log(1))
                RaiseEvent Dbl(Log(CByte(2)))
                RaiseEvent Dbl(Log(CSng(0.1)))
                RaiseEvent Dbl(Log(2147483647))
                x = Log(0): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = Log(-0.0): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                x = Log(-5E-324): RaiseEvent Lng(Err.Number): Err.Clear '@e3
                x = Log(CInt(-1)): RaiseEvent Lng(Err.Number): Err.Clear '@e4
                RaiseEvent Dbl(Log(5E-324))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("0000000000000000")), R("Dbl", D("3fe62e42fefa39ef")), R("Dbl", D("c0026bb1b9b55516")), R("Dbl", D("40357cd0e7006820")), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Lng", L(5)), R("Dbl", D("c0874385446d71c3"))],
            errors: [Er(5, 9, true), Er(5, 10, true), Er(5, 11, true), Er(5, 12, true)]);

        Eval("S05-sqr-types", "Sqr of every numeric type, -0 and the smallest negatives", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim x As Double
                On Error Resume Next
                RaiseEvent Dbl(Sqr(CByte(4)))
                RaiseEvent Dbl(Sqr(CInt(2)))
                RaiseEvent Dbl(Sqr(CSng(2)))
                RaiseEvent Dbl(Sqr(-0.0))
                RaiseEvent Dbl(Sqr(2147483647))
                x = Sqr(-5E-324): RaiseEvent Lng(Err.Number): Err.Clear '@e1
                x = Sqr(CLng(-1)): RaiseEvent Lng(Err.Number): Err.Clear '@e2
                RaiseEvent Dbl(Sqr(5E-324))
                RaiseEvent Dbl(Sqr(1.7976931348623157E+308))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("4000000000000000")), R("Dbl", D("3ff6a09e667f3bcd")), R("Dbl", D("3ff6a09e667f3bcd")), R("Dbl", D("8000000000000000")), R("Dbl", D("40e6a09e66689b2e")), R("Lng", L(5)), R("Lng", L(5)), R("Dbl", D("1e60000000000000")), R("Dbl", D("5fefffffffffffff"))],
            errors: [Er(5, 10, true), Er(5, 11, true)]);

        Eval("S05-pi", "Pi is the Double nearest pi; its Single conversion, formatting and use in the specified functions", ["CS §11.4", "CS §6.9"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Dbl(Pi)
                RaiseEvent Dbl(-Pi)
                RaiseEvent Dbl(Pi / 2)
                RaiseEvent Dbl(Pi * 2)
                RaiseEvent Sngl(CSng(Pi))
                RaiseEvent Txt(CStr(CSng(Pi)))
                RaiseEvent Txt(CStr(Pi))
                RaiseEvent Dbl(Sin(Pi))
                RaiseEvent Dbl(Cos(Pi))
                RaiseEvent Dbl(Tan(Pi))
                RaiseEvent Dbl(Tan(Pi / 2))
                RaiseEvent Dbl(Atn(1) * 4)
                RaiseEvent Dbl(Pi ^ 2)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("400921fb54442d18")), R("Dbl", D("c00921fb54442d18")), R("Dbl", D("3ff921fb54442d18")), R("Dbl", D("401921fb54442d18")), R("Sngl", Sg("40490fdb")), R("Txt", S("3.141593")), R("Txt", S("3.14159265358979")), R("Dbl", D("3ca1a62633145c07")), R("Dbl", D("bff0000000000000")), R("Dbl", D("bca1a62633145c07")), R("Dbl", D("434d02967c31cdb5")), R("Dbl", D("400921fb54442d18")), R("Dbl", D("4023bd3cc9be45de"))]);

        Eval("S05-argument-conversion", "Byte, Integer, Long and Single arguments of the class-2 functions are converted to Double exactly", ["CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Dbl(Sin(CByte(1)))
                RaiseEvent Dbl(Cos(CInt(-3)))
                RaiseEvent Dbl(Tan(CLng(100000)))
                RaiseEvent Dbl(Atn(CSng(0.1)))
                RaiseEvent Dbl(Exp(CSng(0.5)))
                RaiseEvent Dbl(Log(CInt(10)))
                RaiseEvent Dbl(CByte(3) ^ CByte(3))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Dbl", D("3feaed548f090cee")), R("Dbl", D("bfefae04be85e5d2")), R("Dbl", D("bfa250a9d503313d")), R("Dbl", D("3fb983e28938f9ec")), R("Dbl", D("3ffa61298e1e069c")), R("Dbl", D("40026bb1bbb55516")), R("Dbl", D("403b000000000000"))]);

        Eval("S05-math-control-flow", "Branches and loop counts decided by exact boundary results: Exp overflow inside a loop, Tan signs next to a pole, Round halves", ["CS §6.9", "CS §11.4"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim k As Long
                Dim n As Long
                Dim x As Double
                On Error Resume Next
                For k = 700 To 720
                    x = Exp(k) '@exp
                    If Err.Number = 0 Then n = n + 1
                    Err.Clear
                Next
                RaiseEvent Lng(n)
                If Tan(Pi / 2) > 0 Then RaiseEvent Txt("+") Else RaiseEvent Txt("-")
                If Tan(1.5707963267948968) > 0 Then RaiseEvent Txt("+") Else RaiseEvent Txt("-")
                n = 0
                For k = 0 To 20
                    If Round(k + 0.5) Mod 2 = 0 Then n = n + 1
                Next
                RaiseEvent Lng(n)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(10)), R("Txt", S("+")), R("Txt", S("-")), R("Lng", L(21))],
            errors: [Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true), Er(6, 8, true)]);

        Eval("S05-rnd-bits", "Rnd * 2^24 is the generator's NextUInt32 >> 8 exactly (Single times Long is Double)", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
                RaiseEvent Lng(CLng(Rnd * 16777216))
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Lng", L(6621505)), R("Lng", L(5559043)), R("Lng", L(2478835)), R("Lng", L(4172764)), R("Lng", L(2799840)), R("Lng", L(16353536)), R("Lng", L(14756618)), R("Lng", L(10589144))],
            seed: 1);

        Eval("S05-randomize-values", "Randomize converts its argument with CLng (Banker's rounding, error 6 leaves the generator unchanged); Randomize 0 is seed 0", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                On Error Resume Next
                RaiseEvent Sngl(Rnd)
                Randomize 0
                RaiseEvent Sngl(Rnd)
                Randomize 2147483647
                RaiseEvent Sngl(Rnd)
                Randomize 3E+09 '@big
                RaiseEvent Lng(Err.Number)
                RaiseEvent Sngl(Rnd)
                Randomize -2147483648
                RaiseEvent Sngl(Rnd)
                Randomize -0.5
                RaiseEvent Sngl(Rnd)
                Randomize CByte(5)
                RaiseEvent Sngl(Rnd)
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Sngl", Sg("3f48b092")), R("Sngl", Sg("3f5ec904")), R("Sngl", Sg("3efb9b36")), R("Lng", L(6)), R("Sngl", Sg("3f4207c8")), R("Sngl", Sg("3f655313")), R("Sngl", Sg("3f5ec904")), R("Sngl", Sg("3f48b092"))],
            errors: [Er(6, 9, true)],
            seed: 5);

        Eval("S05-rnd-loop", "Twelve draws of Int(Rnd * 100) in a loop", ["CS §11.5", "RT §3"],
            Src("""
            Version 1.0
            Public Sub Main()
                Dim k As Integer
                For k = 1 To 12
                    RaiseEvent Intg(Int(Rnd * 100))
                Next
            End Sub

            Event Byt(ByVal V As Byte)
            Event Intg(ByVal V As Integer)
            Event Lng(ByVal V As Long)
            Event Sngl(ByVal V As Single)
            Event Dbl(ByVal V As Double)
            Event Bool(ByVal V As Boolean)
            Event Txt(ByVal V As String)
            """),
            [R("Intg", I(80)), R("Intg", I(42)), R("Intg", I(88)), R("Intg", I(5)), R("Intg", I(35)), R("Intg", I(86)), R("Intg", I(90)), R("Intg", I(14)), R("Intg", I(24)), R("Intg", I(12)), R("Intg", I(49)), R("Intg", I(98))],
            seed: 77);
    }
}
