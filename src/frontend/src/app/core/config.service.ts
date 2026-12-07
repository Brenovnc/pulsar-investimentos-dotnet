import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AppConfig } from './models';

/** What this deployment allows, from GET /api/config. Until it is known, optional features stay hidden. */
@Injectable({ providedIn: 'root' })
export class ConfigService {
  private readonly http = inject(HttpClient);
  private started?: Promise<void>;

  /** "Simular cotação" (ENABLE_QUOTE_SIMULATION): off means no button, no link and no page. */
  readonly quoteSimulation = signal(false);
  readonly limits = signal<AppConfig['limits'] | null>(null);

  /** Loads once; a failed attempt (API down) is tried again by the next call. Never throws. */
  init(): Promise<void> {
    this.started ??= this.load();
    return this.started;
  }

  private async load(): Promise<void> {
    try {
      const config = await firstValueFrom(this.http.get<AppConfig>('/api/config'));
      this.quoteSimulation.set(config.quoteSimulationEnabled);
      this.limits.set(config.limits);
    } catch {
      this.started = undefined;
    }
  }
}
