interface AwsIpRanges {
  prefixes: { service: string; ip_prefix: string }[];
  ipv6_prefixes: { service: string; ipv6_prefix: string }[];
}

const SERVICE = 'CLOUDFRONT_ORIGIN_FACING';

/**
 * IPs que o CloudFront usa para falar com a origem. A API só acredita no
 * X-Forwarded-For quando a conexão vem deles. Cada deploy atualiza a lista.
 */
export async function loadCloudFrontOriginRanges(): Promise<string[]> {
  const response = await fetch('https://ip-ranges.amazonaws.com/ip-ranges.json', {
    signal: AbortSignal.timeout(30_000),
  });
  if (!response.ok) {
    throw new Error(`Falha ao baixar as faixas de IP da AWS: HTTP ${response.status}`);
  }

  const data = (await response.json()) as AwsIpRanges;
  const ranges = [
    ...data.prefixes.filter((p) => p.service === SERVICE).map((p) => p.ip_prefix),
    ...data.ipv6_prefixes.filter((p) => p.service === SERVICE).map((p) => p.ipv6_prefix),
  ].sort();

  if (ranges.length === 0) {
    throw new Error('A lista da AWS veio sem as faixas do CloudFront.');
  }
  return ranges;
}
