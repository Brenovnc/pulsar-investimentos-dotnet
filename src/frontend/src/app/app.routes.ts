import { Routes } from '@angular/router';
import { authGuard, guestGuard, simulationGuard } from './core/session';

export const routes: Routes = [
  {
    path: 'entrar',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/auth-page').then((m) => m.AuthPage),
    data: { mode: 'login' },
    title: 'Entrar · Pulsar Investimentos',
  },
  {
    path: 'criar-conta',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/auth-page').then((m) => m.AuthPage),
    data: { mode: 'register' },
    title: 'Criar conta · Pulsar Investimentos',
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
      {
        path: '',
        loadComponent: () => import('./pages/dashboard/dashboard').then((m) => m.Dashboard),
        title: 'Painel · Pulsar Investimentos',
      },
      {
        path: 'assinaturas/nova',
        loadComponent: () => import('./pages/new-subscription').then((m) => m.NewSubscription),
        title: 'Nova assinatura · Pulsar Investimentos',
      },
      {
        path: 'simular',
        canActivate: [simulationGuard],
        loadComponent: () => import('./pages/simulate').then((m) => m.Simulate),
        title: 'Simular cotação · Pulsar Investimentos',
      },
      {
        path: 'alertas',
        loadComponent: () => import('./pages/alert-history').then((m) => m.AlertHistory),
        title: 'Histórico de alertas · Pulsar Investimentos',
      },
      {
        path: 'configuracoes',
        loadComponent: () => import('./pages/settings').then((m) => m.Settings),
        title: 'Configurações · Pulsar Investimentos',
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
