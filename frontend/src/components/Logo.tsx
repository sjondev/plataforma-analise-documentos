export function Logo({ size = 32 }: { size?: number }) {
  return <img src="/icons/favicon.svg" width={size} height={size} alt="" style={{ borderRadius: size * 0.22 }} />;
}
