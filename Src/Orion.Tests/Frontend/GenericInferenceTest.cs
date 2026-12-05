namespace Orion.Tests.Frontend
{
	//A generic called bare reads its type and size arguments off its arguments' types, then instantiates as an explicit call would.
	[TestClass]
	public class GenericInferenceTest
	{
		private const string Matmul = @"
T[R,C] matmul<T, R, K, C>(const T[R,K] a, const T[K,C] b)
{
	T[R,C] out;
	for (i32 r = 0; r < R; r++)
	{
		for (i32 c = 0; c < C; c++)
		{
			T total = 0.0:T;
			for (i32 k = 0; k < K; k++)
			{
				total = total + a[r,k] * b[k,c];
			}
			out[r,c] = total;
		}
	}
	return out;
}

void matmul_into<T, R, K, C>(const T[R,K] a, const T[K,C] b, #output T[R,C] out)
{
	out = matmul(a, b);
}
";

		private const string Rows = @"
void row_into(ConstSpan<f32> v, #output f32[2] out)
{
	out[0] = v[0];
	out[1] = v[1];
}
";

		[TestMethod]
		public void SizesComeFromTheArrays()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, Matmul + @"
i32 main()
{
	f32[2,3] a;
	f32[3,4] b;
	f32[2,4] p = matmul(a, b);
	return 0;
}
");
			StringAssert.Contains(cpp, "matmul_f32_2_3_4(a, b)");
		}

		[TestMethod]
		public void AnExplicitAndAnInferredCallShareOneInstance()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, @"
T max<T>(T a, T b)
{
	if (a > b)
	{
		return a;
	}
	return b;
}

i32 main()
{
	return max(3, 7) + max<i32>(1, 2);
}
");
			Assert.AreEqual(2, Harness.Occurrences(cpp, "static i32 max_i32("));
		}

		[TestMethod]
		public void NamedArgumentsInferByName()
		{
			Harness.Compile(@"
T clamp<T>(T v, T lo, T hi)
{
	return v < lo ? lo : (v > hi ? hi : v);
}

i32 main()
{
	return clamp(hi = 5, v = 9, lo = 1);
}
").AssertNoErrors();
		}

		[TestMethod]
		public void ACallInsideAnInstanceInfersFromItsTypes()
		{
			string cpp = Harness.Emit(BackendLanguage.Cpp, Matmul + @"
i32 main()
{
	f64[2,2] a;
	f64[2,2] b;
	f64[2,2] p;
	matmul_into(a, b, p);
	return 0;
}
");
			StringAssert.Contains(Harness.Body(cpp, "matmul_into_f64_2_2_2"), "matmul_f64_2_2_2(a, b)");
		}

		[TestMethod]
		public void ABuildFunctionInfersAndRuns()
		{
			Harness.Compile(@"
T trace<T, N>(const T[N,N] m)
{
	T total = 0.0:T;
	for (i32 i = 0; i < N; i++)
	{
		total = total + m[i,i];
	}
	return total;
}

#build f64 folded()
{
	f64[2,2] m = [1.0, 0.0, 0.0, 2.5]:f64[2,2];
	return trace(m);
}

i32 main()
{
	const f64 t = #run folded();
	return cast<i32>(t);
}
").AssertNoErrors();
		}

		[TestMethod]
		public void AnOutputMayNotAliasAnInput()
		{
			Harness.Compile(Matmul + @"
i32 main()
{
	f32[2,2] a;
	f32[2,2] b;
	matmul_into(a, b, a);
	return 0;
}
").AssertError("passes a to #output out and a to a, which share storage");
		}

		[TestMethod]
		public void DistinctFieldsAreNotAnAlias()
		{
			Harness.Compile(Matmul + @"
struct Pair
{
	f32[2,2] a;
	f32[2,2] b;
}

i32 main()
{
	Pair p = Pair{ a = f32[2,2], b = f32[2,2] };
	matmul_into(p.a, p.a, p.b);
	return 0;
}
").AssertNoErrors();
		}

		[TestMethod]
		public void DistinctConstantRowsAreNotAnAlias()
		{
			Harness.Compile(Rows + @"
i32 main()
{
	f32[2,2] a;
	row_into(a[0], a[1]);
	return 0;
}
").AssertNoErrors();
		}

		[TestMethod]
		public void AnIndexNotKnownUntilRunTimeIsAnAlias()
		{
			Harness.Compile(Rows + @"
i32 main()
{
	f32[2,2] a;
	i32 i = 0;
	i32 j = 1;
	row_into(a[i], a[j]);
	return 0;
}
").AssertError("which share storage");
		}

		[TestMethod]
		public void AScalarPassedByValueIsNotAnAlias()
		{
			Harness.Compile(@"
void scale_into(const f32 k, f32 by, #output f32 out)
{
	out = k * by;
}

i32 main()
{
	f32 x = 2.0:f32;
	scale_into(x, x, x);
	return 0;
}
").AssertNoErrors();
		}
	}
}
