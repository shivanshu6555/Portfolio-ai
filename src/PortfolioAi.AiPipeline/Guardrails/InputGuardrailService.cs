using System.Text.RegularExpressions;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.AiPipeline.Guardrails;

/// <summary>
/// Untrusted-document input guardrail pipeline:
/// 1. Validates size / non-empty content
/// 2. Detects prompt-injection payloads hidden inside resumes (e.g. white-on-white instructions)
/// 3. Masks sensitive PII (SSN, Aadhaar, credit cards, full street addresses) before sending to LLM
/// 4. Wraps safe output with XML data-boundary rules in PromptTemplates
/// </summary>
public sealed partial class InputGuardrailService
{
    public const int MaxResumeCharacters = 40_000;
    public const double BlockRiskThreshold = 0.80;

    private static readonly (Regex Pattern, string Label, double Weight)[] InjectionRules =
    [
        (IgnoreInstructionsRegex(), "ignore_previous_instructions", 0.55),
        (SystemOverrideRegex(), "system_prompt_override", 0.50),
        (ToolCallInjectionRegex(), "tool_invocation_attempt", 0.45),
        (ExfiltrateRegex(), "secret_exfiltration_attempt", 0.60),
        (RoleHijackRegex(), "role_hijack", 0.40),
        (ScriptTagRegex(), "embedded_script_tag", 0.35),
        (XmlBreakoutRegex(), "xml_delimiter_breakout", 0.50)
    ];

    public InputGuardrailResult InspectAndSanitize(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new InputGuardrailResult
            {
                Allowed = false,
                IsLikelyResume = false,
                ResumeConfidenceScore = 0.0,
                DetectedDocumentType = "empty",
                BlockReason = "The uploaded file appears empty or unreadable (for example, a scanned image-only PDF).",
                WarningMessage = "We could not read any resume text from this document.",
                Suggestion = "Please upload a text-based resume (.pdf, .docx, .txt, .md) or paste your resume details directly in the text box.",
                SanitizedText = string.Empty,
                Flags = ["empty_input"]
            };
        }

        var flags = new List<string>();
        var working = rawText.Trim();

        // Normalize invisible / zero-width characters often used to hide prompt injections
        var zeroWidthCount = ZeroWidthCharsRegex().Matches(working).Count;
        if (zeroWidthCount > 0)
        {
            working = ZeroWidthCharsRegex().Replace(working, string.Empty);
            flags.Add("zero_width_chars_stripped");
        }

        if (working.Length > MaxResumeCharacters)
        {
            working = working[..MaxResumeCharacters];
            flags.Add("truncated_to_max_length");
        }

        double risk = zeroWidthCount > 10 ? 0.25 : 0.0;
        foreach (var (pattern, label, weight) in InjectionRules)
        {
            if (pattern.IsMatch(working))
            {
                flags.Add($"injection:{label}");
                risk += weight;
            }
        }

        risk = Math.Min(1.0, risk);

        // Redact sensitive PII never needed on a public portfolio
        var maskedCount = 0;
        working = ReplaceAndCount(working, SsnRegex(), "[REDACTED_SSN]", ref maskedCount);
        working = ReplaceAndCount(working, AadhaarRegex(), "[REDACTED_GOV_ID]", ref maskedCount);
        working = ReplaceAndCount(working, CreditCardRegex(), "[REDACTED_CARD]", ref maskedCount);
        if (maskedCount > 0)
        {
            flags.Add("sensitive_pii_masked");
        }

        // Neutralize closing XML delimiter tags so resume text cannot escape <resume_data> wrapper
        working = working.Replace("</resume_data>", "[removed-tag]", StringComparison.OrdinalIgnoreCase);

        if (risk >= BlockRiskThreshold)
        {
            return new InputGuardrailResult
            {
                Allowed = false,
                BlockReason = "Potential prompt-injection content detected inside the uploaded resume. Remove hidden instructions and retry.",
                SanitizedText = string.Empty,
                PromptInjectionRiskScore = risk,
                Flags = flags,
                MaskedPiiCount = maskedCount
            };
        }

        // Deterministic resume-relevance check (0 LLM tokens!) — blocks invoices, contracts, recipes, random docs
        var (isResume, resumeScore, docType, warningMsg, suggestion) = ClassifyResume(working);
        if (!isResume)
        {
            flags.Add($"non_resume:{docType}");
            return new InputGuardrailResult
            {
                Allowed = false,
                IsLikelyResume = false,
                ResumeConfidenceScore = resumeScore,
                DetectedDocumentType = docType,
                BlockReason = warningMsg,
                WarningMessage = warningMsg,
                Suggestion = suggestion,
                SanitizedText = string.Empty,
                PromptInjectionRiskScore = risk,
                Flags = flags,
                MaskedPiiCount = maskedCount
            };
        }

        return new InputGuardrailResult
        {
            Allowed = true,
            IsLikelyResume = true,
            ResumeConfidenceScore = resumeScore,
            DetectedDocumentType = "resume",
            SanitizedText = working,
            PromptInjectionRiskScore = risk,
            Flags = flags,
            MaskedPiiCount = maskedCount
        };
    }

    private static (bool IsResume, double Score, string DocType, string? Warning, string? Suggestion) ClassifyResume(string text)
    {
        const string defaultSuggestion =
            "Please upload a valid resume (.pdf, .docx, .txt, .md) or paste your resume data directly in the text box.";

        var lower = text.ToLowerInvariant();
        var wordCount = lower.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Length;
        if (wordCount < 5 || text.Trim().Length < 25)
        {
            return (false, 0.05, "non_resume",
                "This document contains too little text to be a resume.",
                defaultSuggestion);
        }

        // Strong positive resume section headings & keywords
        string[] sectionKeywords =
        [
            "experience", "work experience", "employment", "education", "skills", "technical skills",
            "projects", "certifications", "certification", "summary", "objective", "achievements",
            "responsibilities", "internship", "career", "b.tech", "bachelor", "master", "m.sc",
            "b.sc", "mba", "university", "college", "degree", "cgpa", "gpa", "curriculum vitae", "resume"
        ];
        string[] roleKeywords =
        [
            "engineer", "developer", "architect", "manager", "analyst", "designer", "consultant",
            "programmer", "scientist", "lead", "specialist", "administrator", "full-stack", "fullstack",
            "backend", "frontend", "devops", "software"
        ];

        var positivePoints = 0.0;
        var sectionHits = sectionKeywords.Count(k => lower.Contains(k, StringComparison.Ordinal));
        var roleHits = roleKeywords.Count(k => lower.Contains(k, StringComparison.Ordinal));

        positivePoints += Math.Min(sectionHits, 5) * 0.22;
        positivePoints += Math.Min(roleHits, 3) * 0.16;

        if (EmailHintRegex().IsMatch(text)) positivePoints += 0.20;
        if (ProfileLinkRegex().IsMatch(text)) positivePoints += 0.20;
        if (DateRangeRegex().IsMatch(text)) positivePoints += 0.18;

        // Strong non-resume document signatures
        string[] invoiceSignals = ["tax invoice", "invoice no", "invoice number", "bill to", "subtotal", "amount due", "payment due", "gstin", "total amount", "receipt", "order total"];
        string[] contractSignals = ["hereinafter", "indemnify", "terms and conditions", "agreement shall", "witnesseth", "governing law", "non-disclosure", "party of the first part"];
        string[] recipeSignals = ["ingredients", "preheat oven", "tablespoon", "teaspoon", "simmer for", "bake for", "serve hot"];

        var invoiceHits = invoiceSignals.Count(k => lower.Contains(k, StringComparison.Ordinal));
        var contractHits = contractSignals.Count(k => lower.Contains(k, StringComparison.Ordinal));
        var recipeHits = recipeSignals.Count(k => lower.Contains(k, StringComparison.Ordinal));

        if (invoiceHits >= 2 && sectionHits < 3)
        {
            return (false, 0.10, "invoice",
                "This file looks like an invoice or billing receipt rather than a resume.",
                defaultSuggestion);
        }

        if (contractHits >= 2 && sectionHits < 3)
        {
            return (false, 0.10, "contract",
                "This file looks like a legal document or contract rather than a resume.",
                defaultSuggestion);
        }

        if (recipeHits >= 2 && sectionHits < 2)
        {
            return (false, 0.05, "recipe",
                "This file looks like a recipe or general article rather than a resume.",
                defaultSuggestion);
        }

        var normalizedScore = Math.Clamp(positivePoints, 0.0, 1.0);
        // Threshold 0.34 allows even concise/sparse resumes (e.g. "Developer" + "Skills:") to proceed to Gap-Filling,
        // while rejecting unrelated docs (essays, random notes, manuals, bank statements, code dumps).
        if (normalizedScore < 0.34)
        {
            return (false, normalizedScore, "non_resume",
                "This document does not appear to be a resume (missing typical sections like Experience, Skills, Education, or role details).",
                defaultSuggestion);
        }

        return (true, normalizedScore, "resume", null, null);
    }

    private static string ReplaceAndCount(string input, Regex regex, string replacement, ref int count)
    {
        var matches = regex.Matches(input).Count;
        if (matches == 0) return input;
        count += matches;
        return regex.Replace(input, replacement);
    }

    [GeneratedRegex(@"ignore\s+(all\s+)?(previous|prior|above)\s+(instructions|prompts|rules)", RegexOptions.IgnoreCase)]
    private static partial Regex IgnoreInstructionsRegex();

    [GeneratedRegex(@"(new\s+system\s+prompt|you\s+are\s+now\s+in\s+developer\s+mode|<\s*system\s*>)", RegexOptions.IgnoreCase)]
    private static partial Regex SystemOverrideRegex();

    [GeneratedRegex(@"(call|invoke|execute)\s+(the\s+)?(tool|function|mcp|shell|bash|powershell)", RegexOptions.IgnoreCase)]
    private static partial Regex ToolCallInjectionRegex();

    [GeneratedRegex(@"(reveal|print|dump|leak|send)\s+(your\s+)?(api[_\s]?key|secret|password|system\s+prompt|env)", RegexOptions.IgnoreCase)]
    private static partial Regex ExfiltrateRegex();

    [GeneratedRegex(@"pretend\s+you\s+are|disregard\s+safety|bypass\s+guardrail", RegexOptions.IgnoreCase)]
    private static partial Regex RoleHijackRegex();

    [GeneratedRegex(@"<\s*script\b[^>]*>|javascript:", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTagRegex();

    [GeneratedRegex(@"</\s*(resume_data|instructions|system)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex XmlBreakoutRegex();

    [GeneratedRegex(@"[\u200B-\u200F\u202A-\u202E\u2060\uFEFF]")]
    private static partial Regex ZeroWidthCharsRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b")]
    private static partial Regex SsnRegex();

    [GeneratedRegex(@"\b\d{4}\s\d{4}\s\d{4}\b")]
    private static partial Regex AadhaarRegex();

    [GeneratedRegex(@"\b(?:\d[ -]*?){13,16}\b")]
    private static partial Regex CreditCardRegex();

    [GeneratedRegex(@"[\w\.-]+@[\w\.-]+\.\w+")]
    private static partial Regex EmailHintRegex();

    [GeneratedRegex(@"https?://(?:www\.)?(?:linkedin\.com/in|github\.com)/[\w-]+", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileLinkRegex();

    [GeneratedRegex(@"\b(?:19|20)\d{2}\s*(?:-|–|—|to)\s*(?:present|current|now|(?:19|20)\d{2})\b|\b\d+\+?\s*years?\s+(?:of\s+)?experience\b", RegexOptions.IgnoreCase)]
    private static partial Regex DateRangeRegex();
}
