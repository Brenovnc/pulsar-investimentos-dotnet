import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { sourceLabel } from '../core/format';

const STYLES: Record<string, string> = {
  simulated: 'border-line-strong bg-paper text-ink-2',
  brapi: 'border-brand/30 bg-brand-soft text-brand-strong',
  manual: 'border-warn-line bg-warn-soft text-warn',
};

/** Where a quote came from: Simulado, brapi or Manual ("Simular cotação"). Always as text. */
@Component({
  selector: 'app-source-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs font-semibold" [class]="style()"
      [attr.title]="'Fonte da cotação: ' + label()">
      @if (source() === 'manual') { <span aria-hidden="true">✎</span> }
      <span class="sr-only">Fonte: </span>{{ label() }}
    </span>
  `,
})
export class SourceBadge {
  readonly source = input.required<string>();
  protected readonly label = computed(() => sourceLabel(this.source()));
  protected readonly style = computed(() => STYLES[this.source()] ?? STYLES['simulated']);
}
