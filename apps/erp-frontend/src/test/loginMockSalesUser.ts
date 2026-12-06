import { authService } from '../features/auth/api/authService';

export async function loginMockSalesUser(username: string) {
  const { user } = await authService.login({
    organization_code: 'MEDCARE',
    username,
    password: 'test-password',
  });
  return user;
}
