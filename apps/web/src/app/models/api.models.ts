export interface ApiStatus {
  service: string;
  aiProvider: string;
  storageProvider: string;
  rendererReady: boolean;
  docs: string;
}

export interface ThemeDefinition {
  id: string;
  name: string;
  description: string;
  requiredTier: 'free' | 'pro' | string;
  allowedSections: string[];
  bestForRoles: string[];
  accentOptions: string[];
  defaultDesignTokens: Record<string, string>;
}

export interface MissingFieldPrompt {
  field: string;
  label: string;
  question: string;
  tier: 'Mandatory' | 'Recommended' | number | string;
  inputType: string;
  currentValue?: string | null;
}

export interface ChecklistEvaluation {
  isReadyToBuild: boolean;
  missingMandatoryFields: MissingFieldPrompt[];
  recommendedFields: MissingFieldPrompt[];
}

export interface InputGuardrailResult {
  allowed: boolean;
  blockReason?: string | null;
  sanitizedText: string;
  promptInjectionRiskScore: number;
  isLikelyResume?: boolean;
  resumeConfidenceScore?: number;
  detectedDocumentType?: string;
  warningMessage?: string | null;
  suggestion?: string | null;
  flags: string[];
  maskedPiiCount: number;
}

export interface GroundingReport {
  isGrounded: boolean;
  verifiedEntities: string[];
  unsupportedClaims: string[];
  sanitizedWarnings: string[];
}

export interface ExperienceItem {
  company: string;
  role: string;
  startDate?: string | null;
  endDate?: string | null;
  highlights: string[];
}

export interface ProjectItem {
  name: string;
  description?: string | null;
  techStack: string[];
  url?: string | null;
  impact?: string | null;
}

export interface ExtractedProfile {
  fullName?: string | null;
  headline?: string | null;
  summary?: string | null;
  email?: string | null;
  location?: string | null;
  linkedInUrl?: string | null;
  gitHubUrl?: string | null;
  skills: string[];
  experience: ExperienceItem[];
  projects: ProjectItem[];
  certifications: string[];
}

export interface PortfolioSpec {
  schemaVersion: string;
  themeId: string;
  accentToken: string;
  sectionOrder: string[];
  hero: {
    displayName: string;
    headline: string;
    tagline: string;
    primaryCtaLabel: string;
    primaryCtaTarget: string;
  };
  about: {
    bio: string;
    location?: string | null;
    availability?: string | null;
    highlights: string[];
  };
  skillGroups: { category: string; items: string[] }[];
  experience: ExperienceItem[];
  projects: ProjectItem[];
  contact: {
    useContactForm: boolean;
    publicEmail?: string | null;
    linkedInUrl?: string | null;
    gitHubUrl?: string | null;
  };
  seo: { title: string; description: string };
}

export interface PipelineSessionState {
  portfolioId: string;
  userId: string;
  status: 'needs_info' | 'ready' | 'generated' | 'blocked' | string;
  selectedThemeId?: string | null;
  sanitizedResumeText: string;
  profile: ExtractedProfile;
  checklist: ChecklistEvaluation;
  inputGuardrail?: InputGuardrailResult | null;
  activeSpec?: PortfolioSpec | null;
  groundingReport?: GroundingReport | null;
  versionNo: number;
  updatedAt: string;
}

export interface GenerateSpecResponse {
  portfolioId: string;
  status: string;
  versionNo: number;
  selectedThemeId: string;
  portfolioSpec: PortfolioSpec;
  guardrailApproved: boolean;
  grounding: GroundingReport;
  themeViolations: string[];
  ragBlueprintsUsed: { id: string; chunkType: string; roleCategory: string }[];
}

export interface PreviewBuildResult {
  portfolioId: string;
  previewUrl: string;
  themeId: string;
  accentToken: string;
  buildMs: number;
  totalHtmlBytes: number;
  jsFileCount: number;
}

export interface SwitchThemeResponse {
  portfolioId: string;
  selectedThemeId: string;
  versionNo: number;
  llmTokensUsed: number;
  portfolioSpec: PortfolioSpec;
}

export interface PatchSpecResponse {
  portfolioId: string;
  selectedThemeId?: string;
  versionNo: number;
  appliedPatches: { op: string; path: string; value?: unknown }[];
  rejectedPatches?: string[];
  portfolioSpec: PortfolioSpec;
  grounding: GroundingReport;
}

export interface UsageSummary {
  userId: string;
  totalCalls: number;
  totalPromptTokens: number;
  totalCompletionTokens: number;
  totalEstimatedCostUsd: number;
  entries: {
    id: string;
    operation: string;
    modelName: string;
    promptTokens: number;
    completionTokens: number;
    estimatedCostUsd: number;
    latencyMs: number;
    createdAt: string;
  }[];
}
