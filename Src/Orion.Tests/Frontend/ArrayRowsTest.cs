namespace Orion.Tests.Frontend
{
	//A rectangular literal written in rows is the flat row-major literal: the brackets give the shape and nothing else.
	[TestClass]
	public class ArrayRowsTest
	{
		[TestMethod]
		public void RowsEmitWhatTheFlatLiteralDoes()
		{
			string rows = Harness.EmitMain(BackendLanguage.Cpp, "\tf64[2,3] m = [[1.0, 2.0, 3.0], [4.0, 5.0, 6.0]]:f64;");
			string flat = Harness.EmitMain(BackendLanguage.Cpp, "\tf64[2,3] m = [1.0, 2.0, 3.0, 4.0, 5.0, 6.0]:f64[2,3];");
			Assert.AreEqual(flat, rows);
		}

		[TestMethod]
		public void RowsOfValuesEmitWhatTheFlatLiteralDoes()
		{
			string rows = Harness.EmitMain(BackendLanguage.Cpp, "\tf64 x = 2.0;\n\tf64[2,2] m = [[x, 1.0], [0.0, x]]:f64;");
			string flat = Harness.EmitMain(BackendLanguage.Cpp, "\tf64 x = 2.0;\n\tf64[2,2] m = [x, 1.0, 0.0, x]:f64[2,2];");
			Assert.AreEqual(flat, rows);
		}

		[TestMethod]
		public void ASuffixWithNamedExtentsIsHeldToTheRows()
		{
			Harness.Compile(@"
const i32 N = 2;

i32 main()
{
	f64[2,2] m = [[1.0, 0.0], [0.0, 1.0]]:f64[N,N];
	f64[3,3] w = [[1.0, 0.0], [0.0, 1.0]]:f64[N+1,N+1];
	return 0;
}
").AssertError("its rows give 2 by 2, and the suffix says 3 by 3");
		}

		[TestMethod]
		public void ThreeLevelsGiveThreeExtents()
		{
			Harness.CompileMain("\ti32[2,2,2] c = [[[1, 2], [3, 4]], [[5, 6], [7, 8]]]:i32;").AssertNoErrors();
		}

		[TestMethod]
		public void AListTakesAFlatLiteral()
		{
			Harness.CompileMain("\tf64[2,2] m = [[1.0, 0.0], [0.0, 1.0]]:List<f64>;").AssertError("rows make a fixed array");
		}
	}
}
