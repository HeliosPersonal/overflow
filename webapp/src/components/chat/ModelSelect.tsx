'use client';

import {SelectField} from "@/components/ui/SelectField";
import type {ChatModel} from "@/lib/types/chat";

export default function ModelSelect({models, value, onChange, className}: {
    models: ChatModel[];
    value: string;
    onChange: (modelId: string) => void;
    className?: string;
}) {
    return (
        <SelectField
            aria-label="Model"
            className={className}
            options={models.map(m => ({id: m.id, label: m.displayName}))}
            value={value}
            onChange={onChange}
        />
    );
}
