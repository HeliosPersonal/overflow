'use client';

import {SelectField} from "@/components/ui/SelectField";
import type {ChatModel} from "@/lib/types/chat";

export default function ModelSelect({models, value, onChange, className, onCanvas}: {
    models: ChatModel[];
    value: string;
    onChange: (modelId: string) => void;
    className?: string;
    /** True when the select sits directly on the page canvas rather than inside a card. */
    onCanvas?: boolean;
}) {
    return (
        <SelectField
            aria-label="Model"
            className={className}
            onCanvas={onCanvas}
            options={models.map(m => ({id: m.id, label: m.displayName}))}
            value={value}
            onChange={onChange}
        />
    );
}
