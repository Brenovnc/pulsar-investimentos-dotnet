import { HttpErrorResponse } from '@angular/common/http';

// The API answers in English (it is also used by scripts and tests); the interface shows Portuguese.
const TRANSLATIONS: [RegExp, string][] = [
  [/invalid e-mail or password/i, 'E-mail ou senha incorretos.'],
  [/too many attempts/i, 'Muitas tentativas. Tente de novo em alguns minutos.'],
  [/already taken|duplicate/i, 'Já existe uma conta com este e-mail.'],
  [/passwords? must be at least (\d+)/i, 'A senha precisa ter pelo menos $1 caracteres.'],
  [/password is required/i, 'Informe uma senha.'],
  [/valid e-mail|email '.*' is invalid/i, 'Informe um e-mail válido.'],
  [/e-mail already confirmed/i, 'Seu e-mail já está confirmado.'],
  [/could not send the e-mail/i, 'Não foi possível enviar o e-mail agora. Tente de novo em alguns minutos.'],
  [/b3 ticker/i, 'Use um código da B3, como PETR4 ou BOVA11.'],
  [/only simulate quotes for assets you monitor/i, 'Só é possível simular ativos que você monitora.'],
  [/message broker is unavailable/i, 'O Pulsar está indisponível no momento. Tente de novo em instantes.'],
  [/target price must be/i, 'O alvo precisa ser maior que zero e no máximo R$ 1.000.000.'],
  [/price must be greater/i, 'O preço precisa ser maior que zero e no máximo R$ 1.000.000.'],
  [/count must be between (\d+) and (\d+)/i, 'Escolha entre $1 e $2 cotações.'],
  [/percentage must be/i, 'A queda precisa ser maior que 0% e no máximo 100%.'],
  [/window must be between (\d+) and (\d+)/i, 'A janela precisa ter entre 10 segundos e 24 horas.'],
  [/price target limit reached: (\d+) of (\d+)/i, 'Limite atingido: você já usa $1 de $2 alvos de preço. Exclua um para criar outro.'],
  [/pattern limit reached: (\d+) of (\d+)/i, 'Limite atingido: você já usa $1 de $2 padrões. Exclua um para criar outro.'],
  [/csrf/i, 'Sua sessão mudou em outra aba. Recarregue a página e tente de novo.'],
];

function translate(message: string): string | null {
  for (const [pattern, text] of TRANSLATIONS) {
    const match = message.match(pattern);
    if (match) return text.replace(/\$(\d)/g, (_, i: string) => match[Number(i)] ?? '');
  }
  return null;
}

/** One message for the whole failure, ready to show. */
export function errorMessage(err: unknown, fallback = 'Não foi possível concluir agora. Tente de novo.'): string {
  if (!(err instanceof HttpErrorResponse)) return fallback;
  if (err.status === 0) return 'Sem conexão com o servidor. Verifique sua rede e tente de novo.';
  if (err.status === 502 || err.status === 504) return 'A API não respondeu. Ela pode estar reiniciando; tente de novo em instantes.';

  const body = err.error as { title?: string; detail?: string; errors?: Record<string, string[]> } | null;
  const fields = body?.errors ? Object.values(body.errors).flat() : [];
  for (const text of [body?.detail, body?.title, ...fields]) {
    const translated = text ? translate(text) : null;
    if (translated) return translated;
  }
  if (err.status === 429) return 'Muitas tentativas em pouco tempo. Aguarde um minuto e tente de novo.';
  if (err.status === 503) return 'Serviço temporariamente indisponível. Tente de novo em instantes.';
  return fallback;
}

/** Field name (camelCase, as the API sends it) -> first message, translated. */
export function fieldErrors(err: unknown): Record<string, string> {
  if (!(err instanceof HttpErrorResponse)) return {};
  const errors = (err.error as { errors?: Record<string, string[]> } | null)?.errors ?? {};
  const result: Record<string, string> = {};
  for (const [field, messages] of Object.entries(errors)) {
    const first = messages[0];
    if (first) result[field] = translate(first) ?? 'Valor inválido.';
  }
  return result;
}
