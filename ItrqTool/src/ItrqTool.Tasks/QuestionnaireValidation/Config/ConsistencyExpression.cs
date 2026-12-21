using System.Globalization;
using System.Text;

namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

// ── ConsistencyExpression — one side of a consistency rule: an answer, or a calculation over answers ──
//
//   [R-SY-03-01] + [R-SY-03-02]          ([G-X:A-02] - [G-X:A-03]) / [G-X:A-04] * 100
//
// Answer ids stand in square brackets, because they contain hyphens: [R-SY-07] is never read as a
// subtraction. Numbers use a decimal point. Operators + - * / with the usual precedence, left to right,
// parentheses, and a leading minus. Evaluated on doubles; a division by zero has no result.
public sealed class ConsistencyExpression
{
    // A computed divisor this close to 0 is a zero that rounding of doubles left over (0.1 + 0.2 - 0.3).
    private const double ZeroDivisor = 1e-9;

    private readonly IReadOnlyList<Token> _tokens;
    private readonly Node _root;

    private ConsistencyExpression(IReadOnlyList<Token> tokens, Node root)
    {
        _tokens   = tokens;
        _root     = root;
        AnswerIds = tokens.Where(t => t.Kind == TokenKind.Answer).Select(t => t.Text)
            .Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The answer ids used, in order of appearance, each once.</summary>
    public IReadOnlyList<string> AnswerIds { get; }

    /// <summary>True when the side is one answer or one number, i.e. there is nothing to calculate.</summary>
    public bool IsSingleValue => _tokens.Count == 1;

    /// <summary>Parses <paramref name="text"/>. On a problem returns null and says what is wrong and where.</summary>
    public static ConsistencyExpression? TryParse(string? text, out string? error)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "must not be empty";
            return null;
        }
        try
        {
            var tokens = Tokenize(text);
            var root = new Parser(tokens, text.TrimEnd().Length).Parse();
            error = null;
            return new ConsistencyExpression(tokens, root);
        }
        catch (SyntaxException ex)
        {
            error = $"{ex.Message} (position {ex.Position + 1})";
            return null;
        }
    }

    /// <summary>The result with <paramref name="valueOf"/> giving each answer's number; null when it divides by zero.</summary>
    public double? Evaluate(Func<string, double> valueOf)
    {
        ArgumentNullException.ThrowIfNull(valueOf);
        return Evaluate(_root, valueOf) is { } result && double.IsFinite(result) ? result : null;
    }

    /// <summary>The calculation as text, with <paramref name="showAnswer"/> writing each answer.</summary>
    public string Render(Func<string, string> showAnswer)
    {
        ArgumentNullException.ThrowIfNull(showAnswer);
        var text = new StringBuilder();
        foreach (var t in _tokens)
            text.Append(t.Kind switch
            {
                TokenKind.Answer   => showAnswer(t.Text),
                TokenKind.Operator => $" {t.Text} ",
                _                  => t.Text,
            });
        return text.ToString();
    }

    /// <summary>The calculation in normal form (ids in brackets, uniform spacing), to compare rules.</summary>
    public override string ToString() => Render(id => $"[{id}]");

    private static double? Evaluate(Node node, Func<string, double> valueOf)
    {
        switch (node)
        {
            case NumberNode n: return n.Value;
            case AnswerNode a: return valueOf(a.Id);
            case NegateNode g: return -Evaluate(g.Operand, valueOf);
            case BinaryNode b:
                if (Evaluate(b.Left, valueOf) is not { } left || Evaluate(b.Right, valueOf) is not { } right)
                    return null;
                return b.Operator switch
                {
                    '+' => left + right,
                    '-' => left - right,
                    '*' => left * right,
                    _   => Math.Abs(right) < ZeroDivisor ? (double?)null : left / right,
                };
            default:
                throw new InvalidOperationException($"Unknown node {node.GetType().Name}.");
        }
    }

    // ── tokens ──

    private enum TokenKind { Answer, Number, Operator, UnaryMinus, Open, Close }

    private sealed record Token(TokenKind Kind, string Text, int Position);

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            var start = i;
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '[')
            {
                var end = text.IndexOf(']', i);
                if (end < 0)
                    throw new SyntaxException("'[' is not closed by ']'", start);
                var id = text[(i + 1)..end];
                var segments = id.Split(':');
                if (id.Contains('[') || segments.Length > 2
                    || segments.Any(s => string.IsNullOrWhiteSpace(s) || s != s.Trim()))
                    throw new SyntaxException($"'[{id}]' must be [questionId] or [questionId:answerId]", start);
                tokens.Add(new Token(TokenKind.Answer, id, start));
                i = end + 1;
            }
            else if (char.IsAsciiDigit(c))
            {
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] is '.' or ','))
                    i++;
                var number = text[start..i];
                if (number.EndsWith('.')
                    || !double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
                    throw new SyntaxException($"'{number}' is not a number (use a decimal point, e.g. 0.5)", start);
                tokens.Add(new Token(TokenKind.Number, number, start));
            }
            else
            {
                // A minus where a value is expected is a sign, not a subtraction.
                var valueExpected = tokens.Count == 0
                    || tokens[^1].Kind is TokenKind.Operator or TokenKind.UnaryMinus or TokenKind.Open;
                var kind = c switch
                {
                    '-' when valueExpected   => TokenKind.UnaryMinus,
                    '+' or '-' or '*' or '/' => TokenKind.Operator,
                    '('                      => TokenKind.Open,
                    ')'                      => TokenKind.Close,
                    _ => throw new SyntaxException(
                        $"unexpected '{c}' (answer ids stand in square brackets, e.g. [R-SY-07])", start),
                };
                tokens.Add(new Token(kind, c.ToString(), start));
                i++;
            }
        }
        return tokens;
    }

    // ── syntax tree ──

    private abstract record Node;
    private sealed record NumberNode(double Value) : Node;
    private sealed record AnswerNode(string Id) : Node;
    private sealed record NegateNode(Node Operand) : Node;
    private sealed record BinaryNode(char Operator, Node Left, Node Right) : Node;

    // sum = product (("+" | "-") product)* ; product = factor (("*" | "/") factor)* ;
    // factor = "-" factor | "(" sum ")" | answer | number
    private sealed class Parser(IReadOnlyList<Token> tokens, int length)
    {
        private int _next;

        public Node Parse()
        {
            var root = Sum();
            if (_next < tokens.Count)
                throw new SyntaxException(
                    tokens[_next].Kind == TokenKind.Close ? "')' has no matching '('" : "an operator (+ - * /) is missing",
                    tokens[_next].Position);
            return root;
        }

        private Node Sum()
        {
            var left = Product();
            while (Operator('+', '-') is { } op)
                left = new BinaryNode(op.Text[0], left, Product());
            return left;
        }

        private Node Product()
        {
            var left = Factor();
            while (Operator('*', '/') is { } op)
            {
                var right = Factor();
                if (op.Text == "/" && Constant(right) is { } divisor && Math.Abs(divisor) < ZeroDivisor)
                    throw new SyntaxException("division by the constant 0", op.Position);
                left = new BinaryNode(op.Text[0], left, right);
            }
            return left;
        }

        private Node Factor()
        {
            if (_next >= tokens.Count)
                throw new SyntaxException("an answer id or a number is missing at the end", length);

            var t = tokens[_next++];
            switch (t.Kind)
            {
                case TokenKind.Answer:
                    return new AnswerNode(t.Text);
                case TokenKind.Number:
                    return new NumberNode(double.Parse(t.Text, CultureInfo.InvariantCulture));
                case TokenKind.UnaryMinus:
                    return new NegateNode(Factor());
                case TokenKind.Open:
                    var inner = Sum();
                    if (_next >= tokens.Count)
                        throw new SyntaxException("'(' is not closed by ')'", t.Position);
                    if (tokens[_next].Kind != TokenKind.Close)
                        throw new SyntaxException("an operator (+ - * /) is missing", tokens[_next].Position);
                    _next++;
                    return inner;
                default:
                    throw new SyntaxException($"an answer id or a number is missing before '{t.Text}'", t.Position);
            }
        }

        private Token? Operator(char a, char b)
        {
            if (_next >= tokens.Count || tokens[_next].Kind != TokenKind.Operator
                || (tokens[_next].Text[0] != a && tokens[_next].Text[0] != b))
                return null;
            return tokens[_next++];
        }

        // The value of a sub-calculation without answers; null when it uses one.
        private static double? Constant(Node node) => node switch
        {
            NumberNode n => n.Value,
            NegateNode g => -Constant(g.Operand),
            BinaryNode b when Constant(b.Left) is not null && Constant(b.Right) is not null => Evaluate(b, _ => 0),
            _ => null,
        };
    }

    private sealed class SyntaxException(string message, int position) : Exception(message)
    {
        public int Position { get; } = position;
    }
}
