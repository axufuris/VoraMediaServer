import { useState } from 'react';
import {
    systemSettingsAdminService,
    type HardwareAccelerationType,
    type HardwareCapabilities,
    type HardwareTestResult,
} from '../../../api/System/systemSettingsAdminService';
import { autoLabel, devicesFor, deviceLabel, typesFor } from './hardwareAccelerationText';
import FieldLabel from '../Primitives/FieldLabel';


interface HardwareAccelerationPickerProps {
    idPrefix: string;
    type: HardwareAccelerationType;
    device: string;
    hardware: HardwareCapabilities | null;
    allowOff?: boolean;
    serverId?: string;
    onChange: (type: HardwareAccelerationType, device: string) => void;
}

export default function HardwareAccelerationPicker({ idPrefix, type, device, hardware, allowOff = true, serverId, onChange }: HardwareAccelerationPickerProps) {
    const [testing, setTesting] = useState(false);
    const [result, setResult] = useState<HardwareTestResult | null>(null);
    const allDevices = hardware?.devices ?? [];
    const devices = devicesFor(type, allDevices);
    const deviceListed = device === 'Auto' || devices.some(d => d.id === device);
    const types = typesFor(hardware, type).filter(t => allowOff || t.value !== 'Off');

    const changeType = (value: string) => {
        const next = types.find(t => t.value === value)?.value ?? 'Auto';
        const keepDevice = next !== 'Off' && devicesFor(next, allDevices).some(d => d.id === device);
        setResult(null);
        onChange(next, keepDevice ? device : 'Auto');
    };

    const changeDevice = (value: string) => {
        setResult(null);
        onChange(type, value);
    };

    const runTest = async () => {
        setTesting(true);
        setResult(null);
        try {
            setResult(await systemSettingsAdminService.testHardware(type, device, serverId));
        } catch {
            setResult({ success: false, type: null, device: null, message: "Vora couldn't run the test. Check that the server is reachable and try again." });
        } finally {
            setTesting(false);
        }
    };

    return (
        <div className="space-y-3">
            <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
                <div>
                    <FieldLabel htmlFor={`${idPrefix}-type`} info="Which kind of graphics chip does the video work. Auto tests what this machine has and uses the first that works, so change it only if you have several or Auto picks the wrong one. Off uses the processor.">Hardware acceleration</FieldLabel>
                    <select id={`${idPrefix}-type`} value={type} onChange={e => changeType(e.target.value)} className="vora-input cursor-pointer">
                        {types.map(t => <option key={t.value} value={t.value}>{t.value === 'Auto' ? autoLabel(hardware) : t.label}</option>)}
                    </select>
                </div>
                <div>
                    <FieldLabel htmlFor={`${idPrefix}-device`} info="Which card to use when this machine has more than one. Auto picks the first that works.">Device</FieldLabel>
                    <select
                        id={`${idPrefix}-device`}
                        value={device}
                        disabled={type === 'Off'}
                        onChange={e => changeDevice(e.target.value)}
                        className="vora-input cursor-pointer disabled:cursor-not-allowed disabled:opacity-50"
                    >
                        <option value="Auto">Auto</option>
                        {devices.map(d => <option key={d.id} value={d.id}>{deviceLabel(d)}</option>)}
                        {!deviceListed && <option value={device}>{device} (not found)</option>}
                    </select>
                </div>
            </div>
            <div className="flex flex-wrap items-center gap-3">
                <button
                    type="button"
                    onClick={() => { void runTest(); }}
                    disabled={testing || type === 'Off'}
                    className="vora-button-secondary shrink-0 text-sm disabled:cursor-not-allowed disabled:opacity-50"
                >
                    {testing ? 'Testing…' : 'Test hardware'}
                </button>
                <p role="status" className={`min-w-0 flex-1 text-sm ${result?.success ? 'text-[var(--vora-success-text)]' : 'text-[var(--vora-danger-text)]'}`}>
                    {result?.message}
                </p>
            </div>
        </div>
    );
}
