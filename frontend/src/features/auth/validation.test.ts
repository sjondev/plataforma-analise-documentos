import { describe, expect, it } from 'vitest';
import { passwordStrength, validateEmail, validateName, validatePassword } from './validation';

describe('validação de conta', () => {
  it('aceita e-mails válidos e explica os inválidos', () => {
    expect(validateEmail('maria@exemplo.com')).toBeUndefined();
    expect(validateEmail('')).toBe('Informe o e-mail.');
    expect(validateEmail('maria@')).toBe('Informe um e-mail válido.');
  });

  it('exige pelo menos 10 caracteres na senha, como a API', () => {
    expect(validatePassword('curta')).toContain('10 caracteres');
    expect(validatePassword('uma frase longa')).toBeUndefined();
  });

  it('exige nome', () => {
    expect(validateName('   ')).toBe('Informe seu nome.');
  });

  it('mede a força da senha só como dica', () => {
    expect(passwordStrength('curta')).toBe(0);
    expect(passwordStrength('aaaaaaaaaa')).toBe(1);
    expect(passwordStrength('aaaaaaaaa1')).toBe(2);
    expect(passwordStrength('Aaaaaaaaa1!')).toBe(3);
  });
});
