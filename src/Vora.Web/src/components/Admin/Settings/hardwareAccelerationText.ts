import type { GpuVendor, HardwareAccelerationType, HardwareCapabilities, HardwareDevice } from '../../../api/System/systemSettingsAdminService';

export const HARDWARE_ACCELERATION_TYPES: { value: HardwareAccelerationType; label: string }[] = [
    { value: 'Auto', label: 'Auto' },
    { value: 'Nvidia', label: 'NVIDIA (NVENC)' },
    { value: 'QuickSync', label: 'Intel Quick Sync' },
    { value: 'Vaapi', label: 'VAAPI (Intel or AMD)' },
    { value: 'Rockchip', label: 'Rockchip (RKMPP)' },
    { value: 'Amf', label: 'AMD AMF (beta)' },
    { value: 'Off', label: 'Off' },
];

const DETECTED: Record<HardwareAccelerationType, string> = {
    Auto: 'Auto',
    Nvidia: 'NVIDIA',
    QuickSync: 'Intel Quick Sync',
    Vaapi: 'VAAPI',
    Rockchip: 'Rockchip',
    Amf: 'AMD AMF',
    Off: 'Off',
};

const VENDORS_FOR: Record<HardwareAccelerationType, GpuVendor[]> = {
    Auto: ['Nvidia', 'Intel', 'Amd', 'Rockchip', 'Unknown'],
    Nvidia: ['Nvidia'],
    QuickSync: ['Intel', 'Unknown'],
    Vaapi: ['Intel', 'Amd', 'Unknown'],
    Rockchip: ['Rockchip'],
    Amf: ['Amd'],
    Off: [],
};

export const typesFor = (hardware: HardwareCapabilities | null, current: HardwareAccelerationType): { value: HardwareAccelerationType; label: string }[] => {
    if (!hardware) return HARDWARE_ACCELERATION_TYPES;
    return HARDWARE_ACCELERATION_TYPES
        .filter(t => hardware.types.includes(t.value) || t.value === current)
        .map(t => (hardware.types.includes(t.value) ? t : { ...t, label: `${t.label} (not available on this server, Auto is used)` }));
};

export const devicesFor = (type: HardwareAccelerationType, devices: HardwareDevice[]): HardwareDevice[] =>
    devices.filter(d => VENDORS_FOR[type].includes(d.vendor));

const DXGI_PREFIX = 'dxgi:';

export const deviceLabel = (device: HardwareDevice): string => {
    if (device.id.startsWith('/dev/')) return `${device.name} · ${device.id}`;
    if (device.id.startsWith(DXGI_PREFIX)) return `${device.name} · adapter ${device.id.slice(DXGI_PREFIX.length)}`;
    return `${device.name} · GPU ${device.id}`;
};

export const autoLabel = (hardware: HardwareCapabilities | null): string => {
    if (!hardware) return 'Auto';
    return hardware.detected ? `Auto (detected: ${DETECTED[hardware.detected]})` : 'Auto (no GPU found, uses the CPU)';
};
