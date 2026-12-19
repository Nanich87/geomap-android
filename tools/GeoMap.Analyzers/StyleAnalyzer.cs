using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace GeoMap.Analyzers
{
    /// <summary>
    /// GM0001: every type, method and constructor (private ones too) and every non-private property or event has a
    /// <c>/// &lt;summary&gt;</c> (or <c>&lt;inheritdoc/&gt;</c>).
    /// GM0002: a blank line between a multi-line member and the next member.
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
            description: "Members are separated by a blank line; only undocumented single-line fields and properties may be grouped.");

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(MissingSummary, MissingBlankLine);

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
        }

        /// <summary>Checks a type's own summary, its members' summaries and the blank lines between its members.</summary>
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
                        CheckSummary(context, method, method.Identifier, "Method");
                        break;

                    case ConstructorDeclarationSyntax ctor:
                        CheckSummary(context, ctor, ctor.Identifier, "Constructor");
                        break;

                    case PropertyDeclarationSyntax property when !IsPrivate(property.Modifiers, withMembers):
                        CheckSummary(context, property, property.Identifier, "Property");
                        break;

                    case EventDeclarationSyntax ev when !IsPrivate(ev.Modifiers, withMembers):
                        CheckSummary(context, ev, ev.Identifier, "Event");
                        break;

                    case EventFieldDeclarationSyntax evField when !IsPrivate(evField.Modifiers, withMembers):
                        CheckSummary(context, evField, evField.Declaration.Variables[0].Identifier, "Event");
                        break;
                }

                if (previous is not null)
                {
                    CheckBlankLine(context, previous, member);
                }

                previous = member;
            }
        }

        /// <summary>Checks a delegate type's summary.</summary>
        private static void AnalyzeDelegate(SyntaxNodeAnalysisContext context)
        {
            var d = (DelegateDeclarationSyntax)context.Node;
            CheckSummary(context, d, d.Identifier, "Delegate");
        }

        /// <summary>Reports <paramref name="node"/> when no documentation comment precedes it.</summary>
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
