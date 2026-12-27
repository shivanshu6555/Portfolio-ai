import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { HttpErrorResponse } from '@angular/common/http';
import {
  ApiStatus,
  GenerateSpecResponse,
  PipelineSessionState,
  PreviewBuildResult,
  ThemeDefinition,
  UsageSummary
} from './models/api.models';
import { GapAnswersPayload, PortfolioApiService } from './services/portfolio-api.service';
import {
  SAMPLE_FULL_RESUME,
  SAMPLE_INJECTION_RESUME,
  SAMPLE_NON_RESUME,
  SAMPLE_SPARSE_RESUME
} from './data/sample-resumes';

type WizardStep = 'upload' | 'gaps' | 'studio';
type ViewportMode = 'desktop' | 'tablet' | 'mobile';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html'
})
export class AppComponent implements OnInit {
  private readonly api = inject(PortfolioApiService);
  private readonly sanitizer = inject(DomSanitizer);

  // Global status & plan toggle
  readonly apiStatus = signal<ApiStatus | null>(null);
  readonly apiError = signal<string | null>(null);
  readonly themes = signal<ThemeDefinition[]>([]);
  readonly userId = signal<string>('demo-user'); // switch to 'pro-demo' to unlock Pro themes
  readonly isProMode = computed(() => this.userId().startsWith('pro-'));

  // Wizard state
  readonly step = signal<WizardStep>('upload');
  readonly busy = signal<boolean>(false);
  readonly busyLabel = signal<string>('');
  readonly errorMessage = signal<string | null>(null);
  readonly infoMessage = signal<string | null>(null);

  // Step 1 inputs
  resumeText = SAMPLE_FULL_RESUME;
  selectedFile: File | null = null;
  selectedThemeId = 'tech-loaded';
  useContactForm = true;
  exposeEmailPublicly = false;
  readonly documentWarning = signal<{ title: string; suggestion: string; docType?: string } | null>(null);

  // Step 2 session & gap form fields
  readonly session = signal<PipelineSessionState | null>(null);
  gapFullName = '';
  gapHeadline = '';
  gapSummary = '';
  gapEmail = '';
  gapLinkedIn = '';
  gapGitHub = '';
  gapLocation = '';
  gapSkillsCsv = '';
  gapCompany = '';
  gapRole = '';
  gapUseContactForm = true;

  // Step 3 studio state
  readonly generation = signal<GenerateSpecResponse | null>(null);
  readonly previewBuild = signal<PreviewBuildResult | null>(null);
  readonly usage = signal<UsageSummary | null>(null);
  readonly safePreviewUrl = signal<SafeResourceUrl | null>(null);
  readonly rawPreviewUrl = signal<string | null>(null);
  readonly viewport = signal<ViewportMode>('desktop');
  readonly showSpecJson = signal<boolean>(false);
  readonly showLedger = signal<boolean>(false);
  patchInstruction = '';
  lastPatchSummary = '';
  readonly lastRejectedPatches = signal<string[]>([]);
  readonly quickEditChips = [
    'Make the layout more compact with sharp corners',
    'Switch to bold headings and serif font',
    'Rewrite my hero headline to highlight AI & Azure architecture',
    'Move projects before experience'
  ];

  readonly activeTheme = computed(() => {
    const id = this.generation()?.selectedThemeId ?? this.session()?.selectedThemeId ?? this.selectedThemeId;
    return this.themes().find((t) => t.id === id) ?? null;
  });

  readonly activeSpecJson = computed(() => {
    const spec = this.generation()?.portfolioSpec ?? this.session()?.activeSpec;
    return spec ? JSON.stringify(spec, null, 2) : '';
  });

  readonly downloadUrl = computed(() => {
    const id = this.session()?.portfolioId;
    return id ? this.api.getDownloadUrl(id) : '#';
  });

  readonly previewFrameWidth = computed(() => {
    switch (this.viewport()) {
      case 'mobile': return '390px';
      case 'tablet': return '768px';
      default: return '100%';
    }
  });

  async ngOnInit(): Promise<void> {
    await this.loadInitialData();
  }

  async loadInitialData(): Promise<void> {
    try {
      const [status, themes] = await Promise.all([this.api.getStatus(), this.api.getThemes()]);
      this.apiStatus.set(status);
      this.themes.set(themes);
      this.apiError.set(null);
      await this.refreshUsage();
    } catch {
      this.apiError.set('Cannot reach PortfolioAi.Api at http://localhost:5080. Start the backend API and click Retry.');
    }
  }

  togglePlanMode(): void {
    this.userId.set(this.isProMode() ? 'demo-user' : 'pro-demo');
    void this.refreshUsage();
    this.infoMessage.set(
      this.isProMode()
        ? 'Switched to Pro Demo account (unlocks Pro themes & unlimited builds).'
        : 'Switched to Free account (3 monthly builds, free themes only).'
    );
  }

  loadSample(kind: 'full' | 'sparse' | 'injection' | 'non_resume'): void {
    this.selectedFile = null;
    this.errorMessage.set(null);
    this.infoMessage.set(null);
    this.documentWarning.set(null);
    this.resumeText =
      kind === 'full' ? SAMPLE_FULL_RESUME :
      kind === 'sparse' ? SAMPLE_SPARSE_RESUME :
      kind === 'non_resume' ? SAMPLE_NON_RESUME :
      SAMPLE_INJECTION_RESUME;
  }

  clearSelectedFile(): void {
    this.selectedFile = null;
    this.documentWarning.set(null);
  }

  focusTextBox(): void {
    this.selectedFile = null;
    const el = document.getElementById('resume-text-input') as HTMLTextAreaElement | null;
    el?.focus();
    el?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.documentWarning.set(null);
    this.errorMessage.set(null);

    if (!file) {
      this.selectedFile = null;
      return;
    }

    const allowedExts = ['.pdf', '.docx', '.txt', '.md'];
    const lowerName = file.name.toLowerCase();
    if (!allowedExts.some((ext) => lowerName.endsWith(ext))) {
      this.selectedFile = null;
      input.value = '';
      this.documentWarning.set({
        title: `Unsupported file "${file.name}" — please upload a resume document.`,
        suggestion: 'Supported formats: .pdf, .docx, .txt, or .md (max 5 MB). Upload a valid resume file or paste your resume details in the text box below.',
        docType: 'unsupported_format'
      });
      return;
    }

    if (file.size === 0 || file.size > 5 * 1024 * 1024) {
      this.selectedFile = null;
      input.value = '';
      this.documentWarning.set({
        title: file.size === 0 ? `The file "${file.name}" is empty.` : `The file "${file.name}" exceeds the 5 MB limit.`,
        suggestion: 'Please upload a valid resume file under 5 MB or paste your resume data directly in the text box below.',
        docType: file.size === 0 ? 'empty' : 'too_large'
      });
      return;
    }

    this.selectedFile = file;
  }

  selectThemeCard(theme: ThemeDefinition): void {
    this.selectedThemeId = theme.id;
    this.errorMessage.set(null);
  }

  async ingestResume(): Promise<void> {
    this.errorMessage.set(null);
    this.infoMessage.set(null);
    this.documentWarning.set(null);

    if (!this.selectedFile && !this.resumeText.trim()) {
      this.errorMessage.set('Upload a resume file or paste resume text first.');
      return;
    }

    await this.runBusy('Running input guardrails & extracting profile...', async () => {
      const session = this.selectedFile
        ? await this.api.ingestFile(this.selectedFile, this.selectedThemeId, this.userId(), this.useContactForm)
        : await this.api.ingestText(this.resumeText, this.selectedThemeId, this.userId(), this.useContactForm);

      this.session.set(session);
      this.hydrateGapForm(session);
      await this.refreshUsage();
      this.step.set('gaps');
    });
  }

  async submitGapsAndGenerate(): Promise<void> {
    const current = this.session();
    if (!current) return;

    this.errorMessage.set(null);
    this.infoMessage.set(null);

    const parsedSkills = this.gapSkillsCsv
      .split(',')
      .map((s) => s.trim())
      .filter(Boolean);

    const payload: GapAnswersPayload = {
      fullName: this.gapFullName.trim() || undefined,
      headline: this.gapHeadline.trim() || undefined,
      summary: this.gapSummary.trim() || undefined,
      email: this.gapEmail.trim() || undefined,
      linkedInUrl: this.gapLinkedIn.trim() || undefined,
      gitHubUrl: this.gapGitHub.trim() || undefined,
      location: this.gapLocation.trim() || undefined,
      useContactForm: this.gapUseContactForm,
      exposeEmailPublicly: this.exposeEmailPublicly,
      skills: parsedSkills.length > 0 ? parsedSkills : undefined,
      additionalExperience:
        this.gapCompany.trim() && this.gapRole.trim()
          ? [{ company: this.gapCompany.trim(), role: this.gapRole.trim(), highlights: [] }]
          : undefined,
      themeId: this.selectedThemeId
    };

    await this.runBusy('Checking mandatory fields, querying RAG & generating PortfolioSpec...', async () => {
      const updated = await this.api.confirmGaps(current.portfolioId, payload);
      this.session.set(updated);

      if (!updated.checklist.isReadyToBuild) {
        this.errorMessage.set(
          `Still missing mandatory field(s): ${updated.checklist.missingMandatoryFields.map((m) => m.label).join(', ')}`
        );
        return;
      }

      const gen = await this.api.generateSpec(
        updated.portfolioId,
        this.gapUseContactForm,
        this.exposeEmailPublicly,
        this.userId()
      );
      this.generation.set(gen);

      this.busyLabel.set('Compiling zero-JS Astro static portfolio preview...');
      const build = await this.api.buildPreview(updated.portfolioId, gen.portfolioSpec.themeId, gen.portfolioSpec.accentToken);
      this.applyPreviewBuild(build);

      await this.refreshUsage();
      this.step.set('studio');
    });
  }

  async switchTheme(themeId: string, accentToken?: string): Promise<void> {
    const current = this.session();
    if (!current) return;

    this.errorMessage.set(null);
    this.infoMessage.set(null);

    await this.runBusy(`Switching to ${themeId} (0 LLM tokens) & rebuilding static HTML...`, async () => {
      const switched = await this.api.switchThemeZeroTokens(current.portfolioId, themeId, accentToken, this.userId());
      const gen = this.generation();
      if (gen) {
        this.generation.set({
          ...gen,
          selectedThemeId: switched.selectedThemeId,
          versionNo: switched.versionNo,
          portfolioSpec: switched.portfolioSpec
        });
      }

      const build = await this.api.buildPreview(
        current.portfolioId,
        switched.portfolioSpec.themeId,
        switched.portfolioSpec.accentToken
      );
      this.applyPreviewBuild(build);
      await this.refreshUsage();
      this.infoMessage.set(`Switched to "${themeId}" (${build.accentToken}) using 0 LLM tokens in ${build.buildMs} ms.`);
    });
  }

  useQuickEditChip(prompt: string): void {
    this.patchInstruction = prompt;
  }

  async applyPatch(): Promise<void> {
    const current = this.session();
    if (!current || !this.patchInstruction.trim()) return;

    this.errorMessage.set(null);
    this.infoMessage.set(null);
    this.lastRejectedPatches.set([]);

    await this.runBusy('Applying natural-language JSON Patch & rebuilding preview...', async () => {
      const res = await this.api.patchSpec(
        current.portfolioId,
        this.patchInstruction.trim(),
        this.exposeEmailPublicly,
        this.userId()
      );
      const gen = this.generation();
      if (gen) {
        this.generation.set({
          ...gen,
          selectedThemeId: res.selectedThemeId ?? gen.selectedThemeId,
          versionNo: res.versionNo,
          portfolioSpec: res.portfolioSpec,
          grounding: res.grounding
        });
      }
      this.lastPatchSummary = res.appliedPatches.map((p) => `${p.op} ${p.path}`).join(', ');
      this.lastRejectedPatches.set(res.rejectedPatches ?? []);
      this.patchInstruction = '';

      const build = await this.api.buildPreview(
        current.portfolioId,
        res.portfolioSpec.themeId,
        res.portfolioSpec.accentToken
      );
      this.applyPreviewBuild(build);
      await this.refreshUsage();
      this.infoMessage.set(
        res.appliedPatches.length > 0
          ? `Applied ${res.appliedPatches.length} patch(es): ${this.lastPatchSummary}`
          : 'No applicable patch operations were produced for that instruction.'
      );
    });
  }

  startOver(): void {
    this.session.set(null);
    this.generation.set(null);
    this.previewBuild.set(null);
    this.safePreviewUrl.set(null);
    this.rawPreviewUrl.set(null);
    this.errorMessage.set(null);
    this.infoMessage.set(null);
    this.step.set('upload');
  }

  hasMissingField(field: string): boolean {
    return !!this.session()?.checklist.missingMandatoryFields.some((m) => m.field === field);
  }

  private hydrateGapForm(s: PipelineSessionState): void {
    this.gapFullName = s.profile.fullName ?? '';
    this.gapHeadline = s.profile.headline ?? '';
    this.gapSummary = s.profile.summary ?? '';
    this.gapEmail = s.profile.email ?? '';
    this.gapLinkedIn = s.profile.linkedInUrl ?? '';
    this.gapGitHub = s.profile.gitHubUrl ?? '';
    this.gapLocation = s.profile.location ?? '';
    this.gapSkillsCsv = s.profile.skills.join(', ');
    this.gapCompany = '';
    this.gapRole = '';
    this.gapUseContactForm = this.useContactForm;
  }

  private applyPreviewBuild(build: PreviewBuildResult): void {
    this.previewBuild.set(build);
    const abs = this.api.toAbsolutePreviewUrl(build.previewUrl);
    this.rawPreviewUrl.set(abs);
    this.safePreviewUrl.set(this.sanitizer.bypassSecurityTrustResourceUrl(abs));
  }

  private async refreshUsage(): Promise<void> {
    try {
      this.usage.set(await this.api.getUsage(this.userId()));
    } catch {
      // Non-blocking
    }
  }

  private async runBusy(label: string, fn: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.busyLabel.set(label);
    try {
      await fn();
    } catch (err) {
      this.errorMessage.set(this.extractError(err));
    } finally {
      this.busy.set(false);
      this.busyLabel.set('');
    }
  }

  private extractError(err: unknown): string {
    if (err instanceof HttpErrorResponse) {
      if (err.status === 422 && err.error?.status === 'not_resume') {
        this.documentWarning.set({
          title: err.error.warning ?? 'This document does not appear to be a resume.',
          suggestion: err.error.suggestion ?? 'Please upload a valid resume file (.pdf, .docx, .txt, .md) or paste your resume data directly in the text box.',
          docType: err.error.inputGuardrail?.detectedDocumentType ?? 'non_resume'
        });
        this.step.set('upload');
        return err.error.warning ?? 'This document does not appear to be a resume.';
      }
      if (err.status === 422 && err.error?.inputGuardrail) {
        this.session.set({
          portfolioId: err.error.portfolioId,
          userId: this.userId(),
          status: 'blocked',
          sanitizedResumeText: '',
          profile: { skills: [], experience: [], projects: [], certifications: [] },
          checklist: { isReadyToBuild: false, missingMandatoryFields: [], recommendedFields: [] },
          inputGuardrail: err.error.inputGuardrail,
          versionNo: 0,
          updatedAt: new Date().toISOString()
        });
        this.step.set('gaps');
        return err.error.inputGuardrail.blockReason ?? 'Blocked by input guardrail.';
      }
      return err.error?.error ?? err.error?.message ?? `Request failed (${err.status}).`;
    }
    return err instanceof Error ? err.message : 'An unexpected error occurred.';
  }
}
