import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  ApiStatus,
  ExperienceItem,
  GenerateSpecResponse,
  PatchSpecResponse,
  PipelineSessionState,
  PreviewBuildResult,
  ProjectItem,
  SwitchThemeResponse,
  ThemeDefinition,
  UsageSummary
} from '../models/api.models';

export interface GapAnswersPayload {
  fullName?: string;
  headline?: string;
  summary?: string;
  email?: string;
  linkedInUrl?: string;
  gitHubUrl?: string;
  location?: string;
  useContactForm: boolean;
  exposeEmailPublicly: boolean;
  skills?: string[];
  additionalExperience?: ExperienceItem[];
  additionalProjects?: ProjectItem[];
  themeId?: string;
}

@Injectable({ providedIn: 'root' })
export class PortfolioApiService {
  private readonly http = inject(HttpClient);
  readonly baseUrl = environment.apiBaseUrl;
  private readonly api = `${this.baseUrl}/api/v1`;

  getStatus(): Promise<ApiStatus> {
    return firstValueFrom(this.http.get<ApiStatus>(`${this.baseUrl}/`));
  }

  getThemes(): Promise<ThemeDefinition[]> {
    return firstValueFrom(this.http.get<ThemeDefinition[]>(`${this.api}/themes`));
  }

  ingestText(resumeText: string, themeId: string, userId: string, useContactForm: boolean): Promise<PipelineSessionState> {
    return firstValueFrom(
      this.http.post<PipelineSessionState>(`${this.api}/portfolios/ingest-text`, {
        resumeText,
        themeId,
        userId,
        useContactForm
      })
    );
  }

  ingestFile(file: File, themeId: string, userId: string, useContactForm: boolean): Promise<PipelineSessionState> {
    const form = new FormData();
    form.append('file', file);
    const params = new URLSearchParams({
      themeId,
      userId,
      useContactForm: String(useContactForm)
    });
    return firstValueFrom(
      this.http.post<PipelineSessionState>(`${this.api}/portfolios/ingest-file?${params.toString()}`, form)
    );
  }

  confirmGaps(portfolioId: string, answers: GapAnswersPayload): Promise<PipelineSessionState> {
    return firstValueFrom(
      this.http.post<PipelineSessionState>(`${this.api}/portfolios/${portfolioId}/confirm`, answers)
    );
  }

  generateSpec(
    portfolioId: string,
    useContactForm: boolean,
    exposeEmailPublicly: boolean,
    userId?: string
  ): Promise<GenerateSpecResponse> {
    return firstValueFrom(
      this.http.post<GenerateSpecResponse>(`${this.api}/portfolios/${portfolioId}/generate`, {
        useContactForm,
        exposeEmailPublicly,
        userId
      })
    );
  }

  switchThemeZeroTokens(
    portfolioId: string,
    themeId: string,
    accentToken?: string,
    userId?: string
  ): Promise<SwitchThemeResponse> {
    return firstValueFrom(
      this.http.post<SwitchThemeResponse>(`${this.api}/portfolios/${portfolioId}/switch-theme`, {
        themeId,
        accentToken,
        userId
      })
    );
  }

  buildPreview(portfolioId: string, themeOverride?: string, accentOverride?: string): Promise<PreviewBuildResult> {
    return firstValueFrom(
      this.http.post<PreviewBuildResult>(`${this.api}/portfolios/${portfolioId}/build-preview`, {
        themeOverride,
        accentOverride
      })
    );
  }

  patchSpec(
    portfolioId: string,
    instruction: string,
    exposeEmailPublicly: boolean,
    userId?: string
  ): Promise<PatchSpecResponse> {
    return firstValueFrom(
      this.http.post<PatchSpecResponse>(`${this.api}/portfolios/${portfolioId}/patch`, {
        instruction,
        exposeEmailPublicly,
        userId
      })
    );
  }

  getUsage(userId: string): Promise<UsageSummary> {
    return firstValueFrom(this.http.get<UsageSummary>(`${this.api}/usage/${encodeURIComponent(userId)}`));
  }

  getDownloadUrl(portfolioId: string): string {
    return `${this.api}/portfolios/${portfolioId}/download`;
  }

  toAbsolutePreviewUrl(relativeUrl: string): string {
    return relativeUrl.startsWith('http') ? relativeUrl : `${this.baseUrl}${relativeUrl}`;
  }
}
