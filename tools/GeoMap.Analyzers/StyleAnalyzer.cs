namespace GeoMap.Analyzers
{
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.CSharp.Syntax;
    using Microsoft.CodeAnalysis.Diagnostics;

    /// <summary>
    /// GM0001: every type, method and constructor (private ones too) and every non-private property or event has a
    /// <c>/// &lt;summary&gt;</c> (or <c>&lt;inheritdoc/&gt;</c>).
    /// GM0002: a blank line between a multi-line member and the next member, and after the last using directive.
    /// GM0003: braces around the body of every if, else, loop, using, lock and fixed statement and every switch case.
    /// GM0004: no local functions; helpers are private methods of the type.
    /// GM0005: a blank line after every closing brace of a block, before the next statement or case.
    /// GM0006: a documented method, constructor, delegate or indexer describes every parameter and type parameter, and
    /// what it returns unless it returns nothing (void, Task, ValueTask).
    /// GM0007: string.Empty instead of "", except where a constant is required. StyleCop's SA1122 misses some places,
    /// such as the initializers of partial properties.
    /// GM0008: a null check that declares a variable names its type: <c>is double d</c>, not <c>is { } d</c>; without a
    /// variable it is <c>is not null</c>.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class StyleAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>A member without a summary.</summary>
        public static readonly DiagnosticDescriptor MissingSummary = new(
            "GM0001",
            "Missing summary",
            "{0} '{1}' has no /// <summary>",
            "Documentation",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "Document what a type or member is for (docs/code-style.md).");

        /// <summary>Two members without a blank line between them.</summary>
        public static readonly DiagnosticDescriptor MissingBlankLine = new(
            "GM0002",
            "Blank line between members",
            "Leave a blank line before '{0}'",
            "Formatting",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "Members are separated by a blank line, and so are the using directives from the first declaration; only undocumented single-line fields and properties may be grouped.");

        /// <summary>A statement whose body is not a block.</summary>
        public static readonly DiagnosticDescriptor MissingBraces = new(
            "GM0003",
            "Braces required",
            "Put the body of '{0}' in braces",
            "Formatting",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "Every if, else, loop, using, lock, fixed and switch case body is a block, also a single statement (docs/code-style.md).");

        /// <summary>A function declared inside a method.</summary>
        public static readonly DiagnosticDescriptor LocalFunction = new(
            "GM0004",
            "No local functions",
            "Move the local function '{0}' out as a private method",
            "Design",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "Helpers are private methods with a summary, not functions inside methods (docs/code-style.md).");

        /// <summary>A statement right after the closing brace of a block.</summary>
        public static readonly DiagnosticDescriptor MissingBlankLineAfterBlock = new(
            "GM0005",
            "Blank line after a block",
            "Leave a blank line after the closing brace",
            "Formatting",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "A closing brace is followed by a blank line, unless another closing brace, else, catch or finally follows (docs/code-style.md).");

        /// <summary>A documented member that does not describe a parameter or its result.</summary>
        public static readonly DiagnosticDescriptor MissingParamOrReturns = new(
            "GM0006",
            "Parameters and result documented",
            "{0}",
            "Documentation",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "Describe every parameter with <param>, every type parameter with <typeparam> and the result with <returns> (docs/code-style.md).");

        /// <summary>An empty string literal where string.Empty could be used.</summary>
        public static readonly DiagnosticDescriptor EmptyStringLiteral = new(
            "GM0007",
            "Use string.Empty",
            "Use string.Empty instead of \"\"",
            "Readability",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "\"\" is kept only where a constant is required: const, attribute arguments, parameter defaults and patterns (docs/code-style.md).");

        /// <summary>An empty property pattern used as a null check.</summary>
        public static readonly DiagnosticDescriptor EmptyPropertyPattern = new(
            "GM0008",
            "Name the type in a null check",
            "Write '{0}' instead of '{1}'",
            "Readability",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "A null check shows the type it expects: 'is double d' rather than 'is { } d', and 'is not null' rather than 'is { }' (docs/code-style.md).");

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
            MissingSummary,
            MissingBlankLine,
            MissingBraces,
            LocalFunction,
            MissingBlankLineAfterBlock,
            MissingParamOrReturns,
            EmptyStringLiteral,
            EmptyPropertyPattern);

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxNodeAction(
                AnalyzeType,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration,
                SyntaxKind.InterfaceDeclaration,
                SyntaxKind.EnumDeclaration);
            context.RegisterSyntaxNodeAction(AnalyzeDelegate, SyntaxKind.DelegateDeclaration);
            context.RegisterSyntaxNodeAction(AnalyzeUsings, SyntaxKind.CompilationUnit, SyntaxKind.NamespaceDeclaration);
            context.RegisterSyntaxNodeAction(
                AnalyzeBody,
                SyntaxKind.IfStatement,
                SyntaxKind.ElseClause,
                SyntaxKind.ForStatement,
                SyntaxKind.ForEachStatement,
                SyntaxKind.ForEachVariableStatement,
                SyntaxKind.WhileStatement,
                SyntaxKind.DoStatement,
                SyntaxKind.UsingStatement,
                SyntaxKind.LockStatement,
                SyntaxKind.FixedStatement);
            context.RegisterSyntaxNodeAction(AnalyzeSwitchSection, SyntaxKind.SwitchSection);
            context.RegisterSyntaxNodeAction(AnalyzeStatementList, SyntaxKind.Block, SyntaxKind.SwitchSection, SyntaxKind.SwitchStatement);
            context.RegisterSyntaxNodeAction(AnalyzeLocalFunction, SyntaxKind.LocalFunctionStatement);
            context.RegisterSyntaxNodeAction(AnalyzeStringLiteral, SyntaxKind.StringLiteralExpression);
            context.RegisterSyntaxNodeAction(AnalyzeRecursivePattern, SyntaxKind.RecursivePattern);
            context.RegisterSyntaxNodeAction(
                AnalyzeParameters,
                SyntaxKind.MethodDeclaration,
                SyntaxKind.ConstructorDeclaration,
                SyntaxKind.DelegateDeclaration,
                SyntaxKind.IndexerDeclaration,
                SyntaxKind.OperatorDeclaration,
                SyntaxKind.ConversionOperatorDeclaration,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration,
                SyntaxKind.InterfaceDeclaration);
        }

        /// <summary>Checks a type's own summary, its members' summaries and the blank lines between its members.</summary>
        /// <param name="context">The type declaration being analyzed.</param>
        private static void AnalyzeType(SyntaxNodeAnalysisContext context)
        {
            var type = (BaseTypeDeclarationSyntax)context.Node;
            CheckSummary(context, type, type.Identifier, KindName(type));

            if (type is not TypeDeclarationSyntax withMembers)
            {
                return;
            }

            MemberDeclarationSyntax? previous = null;

            foreach (var member in withMembers.Members)
            {
                switch (member)
                {
                    case MethodDeclarationSyntax method:
                    {
                        CheckSummary(context, method, method.Identifier, "Method");
                        break;
                    }

                    case ConstructorDeclarationSyntax ctor:
                    {
                        CheckSummary(context, ctor, ctor.Identifier, "Constructor");
                        break;
                    }

                    case PropertyDeclarationSyntax property when !IsPrivate(property.Modifiers, withMembers):
                    {
                        CheckSummary(context, property, property.Identifier, "Property");
                        break;
                    }

                    case EventDeclarationSyntax ev when !IsPrivate(ev.Modifiers, withMembers):
                    {
                        CheckSummary(context, ev, ev.Identifier, "Event");
                        break;
                    }

                    case EventFieldDeclarationSyntax evField when !IsPrivate(evField.Modifiers, withMembers):
                    {
                        CheckSummary(context, evField, evField.Declaration.Variables[0].Identifier, "Event");
                        break;
                    }
                }

                if (previous is not null)
                {
                    CheckBlankLine(context, previous, member);
                }

                previous = member;
            }
        }

        /// <summary>Reports the first declaration after the using directives when no blank line separates them.</summary>
        /// <param name="context">The compilation unit or namespace being analyzed.</param>
        private static void AnalyzeUsings(SyntaxNodeAnalysisContext context)
        {
            var (usings, members) = context.Node switch
            {
                CompilationUnitSyntax unit => (unit.Usings, unit.Members),
                NamespaceDeclarationSyntax ns => (ns.Usings, ns.Members),
                _ => (default, default),
            };

            if (usings.Count == 0 || members.Count == 0)
            {
                return;
            }

            var text = context.Node.SyntaxTree.GetText(context.CancellationToken);
            var lastUsing = text.Lines.GetLineFromPosition(usings.Last().Span.End).LineNumber;
            var first = members[0];

            // #endif and other directives right after the usings belong to them.
            var content = first.GetLeadingTrivia()
                .SkipWhile(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia) || t.IsDirective)
                .FirstOrDefault(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia));
            var lastDirective = first.GetLeadingTrivia().LastOrDefault(t => t.IsDirective);

            if (lastDirective != default && (content == default || lastDirective.SpanStart < content.SpanStart))
            {
                lastUsing = text.Lines.GetLineFromPosition(lastDirective.Span.End).LineNumber;
            }

            var contentStart = content == default ? first.SpanStart : content.SpanStart;

            if (text.Lines.GetLineFromPosition(contentStart).LineNumber == lastUsing + 1)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingBlankLine, first.GetFirstToken().GetLocation(), Name(first)));
            }
        }

        /// <summary>Checks a delegate type's summary.</summary>
        /// <param name="context">The delegate declaration being analyzed.</param>
        private static void AnalyzeDelegate(SyntaxNodeAnalysisContext context)
        {
            var d = (DelegateDeclarationSyntax)context.Node;
            CheckSummary(context, d, d.Identifier, "Delegate");
        }

        /// <summary>Reports a statement whose body is not a block (an <c>else if</c> counts as braced).</summary>
        /// <param name="context">The statement being analyzed.</param>
        private static void AnalyzeBody(SyntaxNodeAnalysisContext context)
        {
            var (body, keyword) = context.Node switch
            {
                IfStatementSyntax s => (s.Statement, s.IfKeyword),
                ElseClauseSyntax s => (s.Statement, s.ElseKeyword),
                ForStatementSyntax s => (s.Statement, s.ForKeyword),
                CommonForEachStatementSyntax s => (s.Statement, s.ForEachKeyword),
                WhileStatementSyntax s => (s.Statement, s.WhileKeyword),
                DoStatementSyntax s => (s.Statement, s.DoKeyword),
                UsingStatementSyntax s => (s.Statement, s.UsingKeyword),
                LockStatementSyntax s => (s.Statement, s.LockKeyword),
                FixedStatementSyntax s => (s.Statement, s.FixedKeyword),
                _ => (null, default(SyntaxToken)),
            };

            if (body is null or BlockSyntax)
            {
                return;
            }

            if (body is IfStatementSyntax && context.Node is ElseClauseSyntax)
            {
                return;
            }

            // using (a) using (b) { } and fixed (a) fixed (b) { } stack on one block.
            if ((body is UsingStatementSyntax && context.Node is UsingStatementSyntax)
                || (body is FixedStatementSyntax && context.Node is FixedStatementSyntax))
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(MissingBraces, body.GetLocation(), keyword.ValueText));
        }

        /// <summary>Reports a switch case whose statements are not one block: <c>case X: { ...; break; }</c>.</summary>
        /// <param name="context">The switch section being analyzed.</param>
        private static void AnalyzeSwitchSection(SyntaxNodeAnalysisContext context)
        {
            var section = (SwitchSectionSyntax)context.Node;

            if (section.Statements.Count == 1 && section.Statements[0] is BlockSyntax)
            {
                return;
            }

            var label = section.Labels.Last();
            context.ReportDiagnostic(Diagnostic.Create(MissingBraces, label.GetLocation(), label.ToString().TrimEnd(':').Trim()));
        }

        /// <summary>Reports a statement, or a switch case, that starts on the line after a closing brace.</summary>
        /// <param name="context">The block, switch section or switch statement being analyzed.</param>
        private static void AnalyzeStatementList(SyntaxNodeAnalysisContext context)
        {
            IReadOnlyList<SyntaxNode> items = context.Node switch
            {
                BlockSyntax block => block.Statements,
                SwitchSectionSyntax section => section.Statements,
                SwitchStatementSyntax sw => sw.Sections,
                _ => [],
            };

            for (var i = 1; i < items.Count; i++)
            {
                var previous = items[i - 1];

                if (!previous.GetLastToken().IsKind(SyntaxKind.CloseBraceToken))
                {
                    continue;
                }

                var text = previous.SyntaxTree.GetText(context.CancellationToken);
                var previousEnd = text.Lines.GetLineFromPosition(previous.Span.End).LineNumber;
                var next = items[i];
                var content = next.GetLeadingTrivia().FirstOrDefault(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia));
                var contentStart = content == default ? next.SpanStart : content.SpanStart;

                if (text.Lines.GetLineFromPosition(contentStart).LineNumber == previousEnd + 1)
                {
                    context.ReportDiagnostic(Diagnostic.Create(MissingBlankLineAfterBlock, next.GetFirstToken().GetLocation()));
                }
            }
        }

        /// <summary>
        /// Reports a parameter, type parameter or result that the documentation comment does not describe. Members with
        /// <c>&lt;inheritdoc/&gt;</c> or no comment at all (GM0001 covers those) are skipped; so are partial methods without a body,
        /// which the source generator writes.
        /// </summary>
        /// <param name="context">The member being analyzed.</param>
        private static void AnalyzeParameters(SyntaxNodeAnalysisContext context)
        {
            var node = context.Node;
            var doc = node.GetLeadingTrivia()
                .Select(t => t.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>()
                .FirstOrDefault();

            if (doc is null || doc.Content.OfType<XmlEmptyElementSyntax>().Any(e => e.Name.LocalName.Text == "inheritdoc"))
            {
                return;
            }

            var (parameters, typeParameters, returnType, name) = node switch
            {
                MethodDeclarationSyntax m => (m.ParameterList, m.TypeParameterList, m.ReturnType, m.Identifier),
                ConstructorDeclarationSyntax c => (c.ParameterList, null, null, c.Identifier),
                DelegateDeclarationSyntax d => (d.ParameterList, d.TypeParameterList, d.ReturnType, d.Identifier),
                OperatorDeclarationSyntax o => (o.ParameterList, null, o.ReturnType, o.OperatorToken),
                ConversionOperatorDeclarationSyntax o => (o.ParameterList, null, o.Type, o.OperatorKeyword),
                TypeDeclarationSyntax t => (t.ParameterList, t.TypeParameterList, null, t.Identifier),
                _ => ((BaseParameterListSyntax?)null, (TypeParameterListSyntax?)null, (TypeSyntax?)null, default(SyntaxToken)),
            };

            if (node is IndexerDeclarationSyntax indexer)
            {
                parameters = indexer.ParameterList;
                name = indexer.ThisKeyword;
            }

            var tags = doc.Content.OfType<XmlElementSyntax>().ToList();
            var described = new HashSet<string>(
                tags.Where(e => e.StartTag.Name.LocalName.Text is "param" or "typeparam")
                    .SelectMany(e => e.StartTag.Attributes.OfType<XmlNameAttributeSyntax>())
                    .Select(a => a.Identifier.Identifier.ValueText));

            foreach (var parameter in parameters?.Parameters ?? default)
            {
                if (!described.Contains(parameter.Identifier.ValueText))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        MissingParamOrReturns,
                        parameter.Identifier.GetLocation(),
                        $"Describe the parameter '{parameter.Identifier.ValueText}' with <param>"));
                }
            }

            foreach (var typeParameter in typeParameters?.Parameters ?? default)
            {
                if (!described.Contains(typeParameter.Identifier.ValueText))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        MissingParamOrReturns,
                        typeParameter.Identifier.GetLocation(),
                        $"Describe the type parameter '{typeParameter.Identifier.ValueText}' with <typeparam>"));
                }
            }

            if (returnType is not null && ReturnsValue(returnType) && !tags.Any(e => e.StartTag.Name.LocalName.Text == "returns"))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    MissingParamOrReturns,
                    name.GetLocation(),
                    $"Describe what '{name.ValueText}' returns with <returns>"));
            }
        }

        /// <summary>Whether a return type carries a value: not void, Task or ValueTask.</summary>
        /// <param name="type">The declared return type.</param>
        /// <returns>True for any type but void, Task and ValueTask.</returns>
        private static bool ReturnsValue(TypeSyntax type)
        {
            if (type is PredefinedTypeSyntax predefined && predefined.Keyword.IsKind(SyntaxKind.VoidKeyword))
            {
                return false;
            }

            var name = type switch
            {
                QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                SimpleNameSyntax s => s is GenericNameSyntax ? null : s.Identifier.ValueText,
                _ => null,
            };

            return name is not ("Task" or "ValueTask");
        }

        /// <summary>Reports <c>""</c> outside the places where only a constant is allowed.</summary>
        /// <param name="context">The string literal being analyzed.</param>
        private static void AnalyzeStringLiteral(SyntaxNodeAnalysisContext context)
        {
            var literal = (LiteralExpressionSyntax)context.Node;

            if (literal.Token.ValueText.Length != 0 || IsConstantContext(literal))
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(EmptyStringLiteral, literal.GetLocation()));
        }

        /// <summary>Whether a literal sits where C# requires a constant, so string.Empty cannot be used.</summary>
        /// <param name="literal">The string literal.</param>
        /// <returns>True inside a const declaration, an attribute argument, a parameter default or a pattern.</returns>
        private static bool IsConstantContext(LiteralExpressionSyntax literal)
        {
            foreach (var node in literal.Ancestors())
            {
                switch (node)
                {
                    case AttributeArgumentSyntax:
                    case ConstantPatternSyntax:
                    case CaseSwitchLabelSyntax:
                    case EqualsValueClauseSyntax { Parent: ParameterSyntax }:
                    {
                        return true;
                    }

                    case FieldDeclarationSyntax field:
                    {
                        return field.Modifiers.Any(SyntaxKind.ConstKeyword);
                    }

                    case LocalDeclarationStatementSyntax local:
                    {
                        return local.IsConst;
                    }

                    case StatementSyntax:
                    case MemberDeclarationSyntax:
                    {
                        return false;
                    }
                }
            }

            return false;
        }

        /// <summary>Reports <c>{ } x</c> and <c>{ }</c> patterns, naming the type or the null check to write instead.</summary>
        /// <param name="context">The recursive pattern being analyzed.</param>
        private static void AnalyzeRecursivePattern(SyntaxNodeAnalysisContext context)
        {
            var pattern = (RecursivePatternSyntax)context.Node;

            if (pattern.Type is not null
                || pattern.PositionalPatternClause is not null
                || pattern.PropertyPatternClause is not { Subpatterns.Count: 0 })
            {
                return;
            }

            if (pattern.Designation is SingleVariableDesignationSyntax variable)
            {
                if (context.SemanticModel.GetDeclaredSymbol(variable, context.CancellationToken) is not ILocalSymbol local)
                {
                    return;
                }

                // A pattern cannot name a nullable value type: double, not double?.
                var symbol = local.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                    ? nullable.TypeArguments[0]
                    : local.Type;

                // Nor a tuple type: (double X, double Y) would be read as a positional pattern.
                if (symbol.IsTupleType)
                {
                    return;
                }

                var type = symbol.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
                    .ToMinimalDisplayString(context.SemanticModel, pattern.SpanStart);
                context.ReportDiagnostic(Diagnostic.Create(
                    EmptyPropertyPattern,
                    pattern.GetLocation(),
                    $"{type} {variable.Identifier.ValueText}",
                    pattern.ToString()));
            }
            else if (pattern.Designation is null && pattern.Parent is IsPatternExpressionSyntax)
            {
                context.ReportDiagnostic(Diagnostic.Create(EmptyPropertyPattern, pattern.GetLocation(), "not null", pattern.ToString()));
            }
        }

        /// <summary>Reports a local function.</summary>
        /// <param name="context">The local function being analyzed.</param>
        private static void AnalyzeLocalFunction(SyntaxNodeAnalysisContext context)
        {
            var function = (LocalFunctionStatementSyntax)context.Node;
            context.ReportDiagnostic(Diagnostic.Create(LocalFunction, function.Identifier.GetLocation(), function.Identifier.ValueText));
        }

        /// <summary>Reports <paramref name="node"/> when no documentation comment precedes it.</summary>
        /// <param name="context">The analysis context.</param>
        /// <param name="node">The declaration.</param>
        /// <param name="name">Its name, where the diagnostic goes.</param>
        /// <param name="kind">Its kind for the message, e.g. "Method".</param>
        private static void CheckSummary(SyntaxNodeAnalysisContext context, SyntaxNode node, SyntaxToken name, string kind)
        {
            var documented = node.GetLeadingTrivia()
                .Select(t => t.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>()
                .Any(doc => doc.Content.OfType<XmlElementSyntax>().Any(e => e.StartTag.Name.LocalName.Text == "summary")
                            || doc.Content.OfType<XmlEmptyElementSyntax>().Any(e => e.Name.LocalName.Text == "inheritdoc"));

            if (!documented)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingSummary, name.GetLocation(), kind, name.ValueText));
            }
        }

        /// <summary>
        /// Reports <paramref name="next"/> when it starts on the line after <paramref name="previous"/> ends, unless both
        /// are single-line fields, properties or events (a group of declarations may stay together).
        /// </summary>
        /// <param name="context">The analysis context.</param>
        /// <param name="previous">The earlier member.</param>
        /// <param name="next">The member after it.</param>
        private static void CheckBlankLine(SyntaxNodeAnalysisContext context, MemberDeclarationSyntax previous, MemberDeclarationSyntax next)
        {
            if (IsGroupable(previous) && IsGroupable(next))
            {
                return;
            }

            var text = previous.SyntaxTree.GetText(context.CancellationToken);
            var previousEnd = text.Lines.GetLineFromPosition(previous.Span.End).LineNumber;

            // Where the next member really begins: its first comment or attribute, or its first token.
            var content = next.GetLeadingTrivia().FirstOrDefault(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia));
            var contentStart = content == default ? next.SpanStart : content.SpanStart;
            var nextStart = text.Lines.GetLineFromPosition(contentStart).LineNumber;

            if (nextStart == previousEnd + 1)
            {
                context.ReportDiagnostic(Diagnostic.Create(MissingBlankLine, next.GetFirstToken().GetLocation(), Name(next)));
            }
        }

        /// <summary>
        /// A single-line field, property or event without a documentation comment, which may be grouped with others
        /// without blank lines. A documented member gets a blank line, so its comment does not run into the previous one.
        /// </summary>
        /// <param name="member">The member.</param>
        /// <returns>True when it may follow another such member without a blank line.</returns>
        private static bool IsGroupable(MemberDeclarationSyntax member)
        {
            if (member is not (FieldDeclarationSyntax or PropertyDeclarationSyntax or EventFieldDeclarationSyntax))
            {
                return false;
            }

            if (member.GetLeadingTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)))
            {
                return false;
            }

            var span = member.SyntaxTree.GetLineSpan(member.Span);

            return span.StartLinePosition.Line == span.EndLinePosition.Line;
        }

        /// <summary>Whether a member is private: written so, or with no modifier in a class or struct.</summary>
        /// <param name="modifiers">The member's modifiers.</param>
        /// <param name="container">The type that declares it.</param>
        /// <returns>True when only the type can see it.</returns>
        private static bool IsPrivate(SyntaxTokenList modifiers, TypeDeclarationSyntax container)
        {
            if (container is InterfaceDeclarationSyntax)
            {
                return false;
            }

            var accessibility = new[] { SyntaxKind.PublicKeyword, SyntaxKind.InternalKeyword, SyntaxKind.ProtectedKeyword };

            return !modifiers.Any(m => accessibility.Contains(m.Kind()));
        }

        /// <summary>"Class", "Record", … for messages.</summary>
        /// <param name="type">The type declaration.</param>
        /// <returns>The kind's name.</returns>
        private static string KindName(BaseTypeDeclarationSyntax type)
        {
            return type switch
            {
                RecordDeclarationSyntax => "Record",
                StructDeclarationSyntax => "Struct",
                InterfaceDeclarationSyntax => "Interface",
                EnumDeclarationSyntax => "Enum",
                _ => "Class",
            };
        }

        /// <summary>The member's name for messages.</summary>
        /// <param name="member">The member.</param>
        /// <returns>Its name.</returns>
        private static string Name(MemberDeclarationSyntax member)
        {
            return member switch
            {
                MethodDeclarationSyntax m => m.Identifier.ValueText,
                ConstructorDeclarationSyntax c => c.Identifier.ValueText,
                PropertyDeclarationSyntax p => p.Identifier.ValueText,
                FieldDeclarationSyntax f => f.Declaration.Variables[0].Identifier.ValueText,
                EventFieldDeclarationSyntax e => e.Declaration.Variables[0].Identifier.ValueText,
                BaseTypeDeclarationSyntax t => t.Identifier.ValueText,
                _ => member.Kind().ToString(),
            };
        }
    }
}
