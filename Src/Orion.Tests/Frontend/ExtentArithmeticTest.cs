namespace Orion.Tests.Frontend
{
	//An extent may be + - * over literals, constants and size parameters, folded once every name is known.
	[TestClass]
	public class ExtentArithmeticTest
	{
		[TestMethod]
		public void ArithmeticOverAConstantFolds()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, @"
const i32 N = 3;

i32 main()
{
	i32[(N+1)*2] xs;
	return xs.Length;
}
");
			StringAssert.Contains(cpp, "std::array<i32, 8>");
		}

		[TestMethod]
		public void SubtractionGroupsAsWritten()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, @"
const i32 N = 5;
const i32 K = 3;

i32 main()
{
	f32[N-(K-1)] xs;
	f32[N-K-1] ys;
	return xs.Length + ys.Length;
}
");
			StringAssert.Contains(cpp, "std::array<f32, 3>");
			StringAssert.Contains(cpp, "std::array<f32, 1>");
		}

		[TestMethod]
		public void ASizeParameterFoldsPerInstance()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, @"
T[R*C] flatten<T, R, C>(const T[R,C] m)
{
	T[R*C] out;
	for (i32 r = 0; r < R; r++)
	{
		for (i32 c = 0; c < C; c++)
		{
			out[r * C + c] = m[r,c];
		}
	}
	return out;
}

i32 main()
{
	f32[2,3] a;
	f64[4,4] b;
	f32[6] x = flatten<f32, 2, 3>(a);
	f64[16] y = flatten<f64, 4, 4>(b);
	return 0;
}
");
			StringAssert.Contains(Harness.Body(cpp, "flatten_f32_2_3"), "std::array<f32, 6>");
			StringAssert.Contains(Harness.Body(cpp, "flatten_f64_4_4"), "std::array<f64, 16>");
		}

		[TestMethod]
		public void AStructFieldIsSizedByArithmetic()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, @"
struct Aug<T, N>
{
	T[N, 2*N] m;
}

i32 main()
{
	Aug<f64, 3> a = Aug<f64, 3>{ m = f64[3, 6] };
	return a.m[0].Length;
}
");
			StringAssert.Contains(cpp, "std::array<std::array<f64, 6>, 3> m;");
		}

		[TestMethod]
		public void AnUnknownNameInArithmeticIsReported()
		{
			Harness.CompileMain("\tf32[Rows*2] xs;").AssertError("extent `Rows` does not name an integer constant");
		}

		[TestMethod]
		public void ANegativeResultIsReported()
		{
			Harness.Compile(@"
const i32 N = 3;

i32 main()
{
	f32[N-5] xs;
	return 0;
}
").AssertError("an extent cannot be negative");
		}
	}
}
