import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { AlertsService } from '../core/alerts.service';
import { errorMessage } from '../core/api-errors';
import { Clock } from '../core/clock';
import { describeAlert, formatDateTime, relativeTime } from '../core/format';
import { Alert } from '../core/models';
import { ToastService } from '../core/toast.service';
import { Icon } from './icon';
import { SourceBadge } from './source-badge';

/** One alert, in the dashboard list (compact) or in the history. */
@Component({
  selector: 'app-alert-item',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, SourceBadge],
  template: `
    @let a = current();
    <article class="flex gap-3 px-4 py-3" [class.animate-arrive]="fresh()" [attr.aria-labelledby]="'alert-' + a.id">
      <span class="mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-full"
        [class]="a.kind === 'price' ? 'bg-brand-soft text-brand-strong' : 'bg-paper text-ink-2 border border-line'">
        <app-icon [name]="a.kind === 'price' ? 'target' : 'wave'" [size]="16" />
      </span>
      <div class="min-w-0 flex-1">
        <div class="flex flex-wrap items-baseline gap-x-2 gap-y-0.5">
          <h3 class="text-sm font-semibold text-ink" [id]="'alert-' + a.id">{{ text().title }}</h3>
          @if (!a.readAt) {
            <span class="inline-flex items-center gap-1 text-xs font-semibold text-brand-strong">
              <span class="size-1.5 rounded-full bg-brand" aria-hidden="true"></span>Novo
            </span>
          }
        </div>
        <p class="mt-0.5 text-sm break-words text-ink-2 tabular-nums">{{ text().detail }}</p>
        <div class="mt-1.5 flex flex-wrap items-center gap-x-3 gap-y-1.5 text-xs text-ink-3">
          <span class="text-ink-3">{{ a.kind === 'price' ? 'Preço' : 'Padrão' }}</span>
          <time [attr.datetime]="a.receivedAt" [attr.title]="when()">
            {{ compact() ? relative() : when() }}
          </time>
          <app-source-badge [source]="a.source" />
          <span class="ml-auto">
            @if (a.readAt) {
              <span class="inline-flex items-center gap-1 text-ink-3"><app-icon name="check" [size]="14" />Lido</span>
            } @else {
              <button type="button" class="btn-ghost btn-sm -my-1" (click)="markRead()" [disabled]="busy()">
                <app-icon name="check" [size]="14" />Marcar como lido<span class="sr-only">: {{ text().title }}</span>
              </button>
            }
          </span>
        </div>
      </div>
    </article>
  `,
})
export class AlertItem {
  private readonly alerts = inject(AlertsService);
  private readonly toast = inject(ToastService);
  private readonly clock = inject(Clock);

  readonly alert = input.required<Alert>();
  readonly compact = input(false);

  /** Local copy, so the history page sees the "read" state without reloading. */
  private readonly override = signal<Alert | null>(null);
  protected readonly current = computed(() => {
    const o = this.override();
    return o && o.id === this.alert().id ? o : this.alert();
  });
  protected readonly busy = signal(false);
  protected readonly text = computed(() => describeAlert(this.current()));
  protected readonly fresh = computed(() => this.alerts.fresh().has(this.current().id));
  protected readonly when = computed(() => formatDateTime(this.current().receivedAt, this.clock.now()));
  protected readonly relative = computed(() => relativeTime(this.current().receivedAt, this.clock.now()));

  protected async markRead(): Promise<void> {
    this.busy.set(true);
    try {
      this.override.set(await this.alerts.markRead(this.current()));
    } catch (err) {
      this.toast.show(errorMessage(err, 'Não foi possível marcar o alerta como lido.'), 'error');
    } finally {
      this.busy.set(false);
    }
  }
}
