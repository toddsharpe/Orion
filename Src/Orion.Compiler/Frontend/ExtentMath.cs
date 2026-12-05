using System;
using System.Collections.Generic;
using System.Linq;

namespace Orion.Frontend
{
	//An extent as written -- `8`, `Window`, `R*C`, `(N+1)*2` -- read back for the names it holds and folded once each is known.
	internal static class ExtentMath
	{
		internal static IEnumerable<string> Names(string text) => Tokens(text).Where(i => char.IsLetter(i[0]) || i[0] == '_');

		//The extent with each name the lookup knows replaced by its value; a name it does not know stays for a later fold.
		internal static string Substitute(string text, Func<string, int?> lookup) =>
			string.Concat(Tokens(text).Select(i => (char.IsLetter(i[0]) || i[0] == '_') && lookup(i) is int value ? value.ToString() : i));

		//The extent's value, or null while any name in it is unknown to the lookup.
		internal static long? Eval(string text, Func<string, int?> lookup)
		{
			List<string> tokens = [.. Tokens(text)];
			int at = 0;
			long? result = Sum(tokens, ref at, lookup);
			return at == tokens.Count ? result : null;
		}

		private static long? Sum(List<string> tokens, ref int at, Func<string, int?> lookup)
		{
			long? total = Product(tokens, ref at, lookup);
			while (at < tokens.Count && (tokens[at] == "+" || tokens[at] == "-"))
			{
				bool add = tokens[at++] == "+";
				long? next = Product(tokens, ref at, lookup);
				total = total == null || next == null ? null : add ? total + next : total - next;
			}
			return total;
		}

		private static long? Product(List<string> tokens, ref int at, Func<string, int?> lookup)
		{
			long? total = Atom(tokens, ref at, lookup);
			while (at < tokens.Count && tokens[at] == "*")
			{
				at++;
				long? next = Atom(tokens, ref at, lookup);
				total = total == null || next == null ? null : total * next;
			}
			return total;
		}

		private static long? Atom(List<string> tokens, ref int at, Func<string, int?> lookup)
		{
			if (at >= tokens.Count)
				return null;

			string token = tokens[at++];
			if (token == "(")
			{
				long? inner = Sum(tokens, ref at, lookup);
				if (at < tokens.Count && tokens[at] == ")")
					at++;
				return inner;
			}

			if (char.IsDigit(token[0]))
				return long.Parse(token);

			return lookup(token);
		}

		private static IEnumerable<string> Tokens(string text)
		{
			int i = 0;
			while (i < text.Length)
			{
				char c = text[i];
				if (char.IsWhiteSpace(c))
				{
					i++;
					continue;
				}

				int start = i;
				if (char.IsLetterOrDigit(c) || c == '_')
				{
					while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
						i++;
				}
				else
				{
					i++;
				}

				yield return text[start..i];
			}
		}
	}
}
