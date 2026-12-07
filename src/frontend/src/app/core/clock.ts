import { Injectable, signal } from '@angular/core';

/** Current time, ticking every second, for "há 4 s" and the late-quote check. */
@Injectable({ providedIn: 'root' })
export class Clock {
  private readonly _now = signal(Date.now());
  readonly now = this._now.asReadonly();

  constructor() {
    setInterval(() => this._now.set(Date.now()), 1000);
  }
}
