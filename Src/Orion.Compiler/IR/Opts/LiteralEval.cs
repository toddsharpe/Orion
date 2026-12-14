using Orion.Diagnostics;
using Orion.Symbols;
using System.Collections.Generic;
using System.Diagnostics;
using System;
using TypeCode = Orion.Symbols.TypeCode;

namespace Orion.IR.Opts
{
	//Arithmetic on literals folds to its value: `x = 2 + 3` becomes `x = 5`.
	public static class LiteralEval
	{
		public static void Run(SourceFunctionSymbol func, List<Message> messages)
		{
			messages.Trace("## Literal Eval ##");

			foreach (LinkedListNode<Tac> current in func.Tacs.EnumerateNodes())
			{
				if (current.Value is not ResultTac resultTac || resultTac.Result == null)
					continue;

				if (resultTac.Result.Type is not PrimitiveTypeSymbol)
					continue;

				switch (current.Value)
				{
					case BinaryTac bin when bin.Operand1 is LiteralSymbol lit1 && bin.Operand2 is LiteralSymbol lit2:
					{
						messages.Trace($"Candidate: {bin}");
						if (Fold(bin, lit1, lit2) is object value)
							Replace(func, current, bin.Result, value, messages);
					}
					break;

					case UnaryTac unary when unary.Operand1 is LiteralSymbol lit:
					{
						messages.Trace($"Candidate: {unary}");
						if (Fold(unary, lit) is object value)
							Replace(func, current, unary.Result, value, messages);
					}
					break;
				}
			}
		}

		//A binary op on two known values, or null when it does not fold: the executor asks this too, so a build call can take `Width - 1`.
		internal static object Fold(BinaryTac bin, LiteralSymbol lit1, LiteralSymbol lit2)
		{
			if (bin.Result?.Type is not PrimitiveTypeSymbol)
				return null;

			//A `*` or `/` composes measures, so its operands may differ in measure but never in code.
			bool isShift = bin.Op is BinaryTacOp.ShiftLeft or BinaryTacOp.ShiftRight;
			Trace.Assert(isShift || IdentityCast.SameRuntime(lit1.Type, lit2.Type));

			//A bool result passes the guard above with two enum operands, whose comparison nothing here folds.
			if (lit1.Type is not PrimitiveTypeSymbol builtin)
				return null;

			if (Language.IsFloat(builtin))
				return FoldFloat(bin.Op, builtin.Code, lit1.Value, lit2.Value);

			return (bin.Op, builtin.Code) switch
			{
				(BinaryTacOp.BitAnd, TypeCode.@bool) => (bool)lit1.Value & (bool)lit2.Value,
				(BinaryTacOp.BitOr, TypeCode.@bool) => (bool)lit1.Value | (bool)lit2.Value,
				(BinaryTacOp.BitXor, TypeCode.@bool) => (bool)lit1.Value ^ (bool)lit2.Value,
				(BinaryTacOp.And, TypeCode.@bool) => (bool)lit1.Value && (bool)lit2.Value,
				(BinaryTacOp.Or, TypeCode.@bool) => (bool)lit1.Value || (bool)lit2.Value,

				(BinaryTacOp.Add, TypeCode.str) => (string)lit1.Value + (string)lit2.Value,

				(BinaryTacOp.BitAnd or BinaryTacOp.BitOr or BinaryTacOp.BitXor
					or BinaryTacOp.ShiftLeft or BinaryTacOp.ShiftRight, _)
					=> FoldBits(bin.Op, builtin.Code, lit1.Value, lit2.Value),

				_ => FoldInteger(bin.Op, builtin.Code, lit1.Value, lit2.Value),
			};
		}

		//A unary op on a known value, or null when it does not fold.
		internal static object Fold(UnaryTac unary, LiteralSymbol lit)
		{
			if (unary.Result?.Type is not PrimitiveTypeSymbol || lit.Type is not PrimitiveTypeSymbol builtin)
				return null;

			return (unary.Op, builtin.Code) switch
			{
				(UnaryTacOp.BitNot, _) => FoldBitNot(builtin.Code, lit.Value),

				(UnaryTacOp.Negate, TypeCode.f32) => (object)(float)(-Convert.ToDouble(lit.Value)),
				(UnaryTacOp.Negate, TypeCode.f64) => (object)(-Convert.ToDouble(lit.Value)),

				_ => FoldUnary(unary.Op, builtin.Code, lit.Value),
			};
		}

		//The folded value, interned in the function's table and written over the tac as a plain assign.
		private static void Replace(SourceFunctionSymbol func, LinkedListNode<Tac> current, NamedDataSymbol result, object value, List<Message> messages)
		{
			if (!func.Table.TryGet(value, result.Type, out LiteralSymbol literal))
			{
				literal = new LiteralSymbol(value, result.Type);
				func.Table.Add(literal);
			}

			AssignTac replace = new AssignTac(result, literal);
			messages.Trace($"\tResult: {replace}");
			current.Value = replace;
		}

		private static object FoldFloat(BinaryTacOp op, TypeCode code, object left, object right)
		{
			double da = Convert.ToDouble(left), db = Convert.ToDouble(right);
			switch (op)
			{
				case BinaryTacOp.LessThan: return da < db;
				case BinaryTacOp.LessThanEqual: return da <= db;
				case BinaryTacOp.GreaterThan: return da > db;
				case BinaryTacOp.GreaterThanEqual: return da >= db;
				case BinaryTacOp.Equals: return da == db;
				case BinaryTacOp.NotEquals: return da != db;
			}

			if (op is not (BinaryTacOp.Add or BinaryTacOp.Subtract or BinaryTacOp.Multiply or BinaryTacOp.Divide))
				return null;

			if (code == TypeCode.f32)
			{
				float a = Convert.ToSingle(left), b = Convert.ToSingle(right);
				float r = op switch
				{
					BinaryTacOp.Add => a + b,
					BinaryTacOp.Subtract => a - b,
					BinaryTacOp.Multiply => a * b,
					BinaryTacOp.Divide => a / b,
					_ => throw new NotImplementedException($"LiteralEval.FoldFloat: {op}"),
				};
				return float.IsFinite(r) ? (object)r : null;
			}

			double d = op switch
			{
				BinaryTacOp.Add => da + db,
				BinaryTacOp.Subtract => da - db,
				BinaryTacOp.Multiply => da * db,
				BinaryTacOp.Divide => da / db,
				_ => throw new NotImplementedException($"LiteralEval.FoldFloat: {op}"),
			};
			return double.IsFinite(d) ? (object)d : null;
		}

		private static object FoldBits(BinaryTacOp op, TypeCode code, object left, object right)
		{
			if (!TryUnsigned(code, left, out ulong a) || !TryWidth(code, out int width))
				return null;

			int count = 0;
			ulong b = 0;
			if (op == BinaryTacOp.ShiftLeft || op == BinaryTacOp.ShiftRight)
			{
				if (right is not (sbyte or short or int or long or byte or ushort or uint or ulong))
					return null;
				//Masked at the 32 bits a narrower width is shifted in, as every target masks it.
				count = (int)(Convert.ToInt64(right) & (width == 64 ? 63 : 31));
			}
			else if (!TryUnsigned(code, right, out b))
			{
				return null;
			}

			bool signed = Language.IsSigned(code);

			ulong result = op switch
			{
				BinaryTacOp.BitAnd => a & b,
				BinaryTacOp.BitOr => a | b,
				BinaryTacOp.BitXor => a ^ b,
				BinaryTacOp.ShiftLeft => a << count,
				BinaryTacOp.ShiftRight => signed
					? unchecked((ulong)(SignExtend(a, width) >> count))
					: a >> count,
				_ => throw new NotImplementedException($"LiteralEval.FoldBits: {op}"),
			};

			return Narrow(code, result);
		}

		private static object FoldInteger(BinaryTacOp op, TypeCode code, object left, object right)
		{
			if (!TryUnsigned(code, left, out ulong a) || !TryUnsigned(code, right, out ulong b) || !TryWidth(code, out int width))
				return null;

			bool signed = Language.IsSigned(code);
			long sa = SignExtend(a, width), sb = SignExtend(b, width);

			switch (op)
			{
				case BinaryTacOp.Equals: return a == b;
				case BinaryTacOp.NotEquals: return a != b;
				case BinaryTacOp.LessThan: return signed ? sa < sb : a < b;
				case BinaryTacOp.LessThanEqual: return signed ? sa <= sb : a <= b;
				case BinaryTacOp.GreaterThan: return signed ? sa > sb : a > b;
				case BinaryTacOp.GreaterThanEqual: return signed ? sa >= sb : a >= b;
			}

			if (op is not (BinaryTacOp.Add or BinaryTacOp.Subtract or BinaryTacOp.Multiply or BinaryTacOp.Divide or BinaryTacOp.Mod))
				return null;

			if (op is BinaryTacOp.Divide or BinaryTacOp.Mod && (b == 0 || (signed && sb == -1 && sa == long.MinValue)))
				return null;

			ulong bits = op switch
			{
				BinaryTacOp.Add => unchecked(a + b),
				BinaryTacOp.Subtract => unchecked(a - b),
				BinaryTacOp.Multiply => unchecked(a * b),
				BinaryTacOp.Divide => signed ? unchecked((ulong)(sa / sb)) : a / b,
				BinaryTacOp.Mod => signed ? unchecked((ulong)(sa % sb)) : a % b,
				_ => throw new NotImplementedException($"LiteralEval.FoldInteger: {op}"),
			};

			return Narrow(code, bits);
		}

		private static object FoldUnary(UnaryTacOp op, TypeCode code, object value)
		{
			if (!TryUnsigned(code, value, out ulong a))
				return null;

			return op switch
			{
				UnaryTacOp.Increment => Narrow(code, unchecked(a + 1)),
				UnaryTacOp.Decrement => Narrow(code, unchecked(a - 1)),
				UnaryTacOp.Negate => Narrow(code, unchecked(0UL - a)),
				_ => null,
			};
		}

		private static object FoldBitNot(TypeCode code, object value)
		{
			if (!TryUnsigned(code, value, out ulong v))
				return null;

			return Narrow(code, ~v);
		}

		private static bool TryWidth(TypeCode code, out int width)
		{
			width = code switch
			{
				TypeCode.i8 or TypeCode.u8 => 8,
				TypeCode.i16 or TypeCode.u16 => 16,
				TypeCode.i32 or TypeCode.u32 => 32,
				TypeCode.i64 or TypeCode.u64 => 64,
				_ => 0,
			};
			return width != 0;
		}

		private static bool TryUnsigned(TypeCode code, object value, out ulong bits)
		{
			bits = 0;
			if (!TryWidth(code, out int width) || value is not (sbyte or short or int or long or byte or ushort or uint or ulong))
				return false;

			bits = ToUnsigned(value, width);
			return true;
		}

		private static ulong ToUnsigned(object value, int width)
		{
			ulong mask = width == 64 ? ulong.MaxValue : (1UL << width) - 1;
			ulong bits = value switch
			{
				sbyte v => unchecked((ulong)v),
				short v => unchecked((ulong)v),
				int v => unchecked((ulong)v),
				long v => unchecked((ulong)v),
				byte v => v,
				ushort v => v,
				uint v => v,
				ulong v => v,
				_ => 0,
			};
			return bits & mask;
		}

		private static long SignExtend(ulong bits, int width)
		{
			if (width == 64)
				return unchecked((long)bits);

			ulong sign = 1UL << (width - 1);
			return (bits & sign) != 0 ? unchecked((long)(bits | ~((1UL << width) - 1))) : (long)bits;
		}

		private static object Narrow(TypeCode code, ulong bits) => code switch
		{
			TypeCode.i8 => unchecked((sbyte)bits),
			TypeCode.i16 => unchecked((short)bits),
			TypeCode.i32 => unchecked((int)bits),
			TypeCode.i64 => unchecked((long)bits),
			TypeCode.u8 => unchecked((byte)bits),
			TypeCode.u16 => unchecked((ushort)bits),
			TypeCode.u32 => unchecked((uint)bits),
			TypeCode.u64 => bits,
			_ => null,
		};
	}
}
