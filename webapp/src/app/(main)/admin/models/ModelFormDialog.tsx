'use client';

import {useState} from "react";
import {Button} from "@/components/ui/Button";
import Dialog from "@/components/ui/Dialog";
import {TextInput} from "@/components/ui/Field";
import {SelectField} from "@/components/ui/SelectField";
import {Switch} from "@/components/ui/Switch";
import {modelFormSchema, type ModelFormInput} from "@/lib/schemas/admin-models";
import type {AdminModel, OllamaModel} from "@/lib/types/admin-models";

const EMPTY: ModelFormInput = {id: "", displayName: "", contextWindow: 32768, supportsTools: false, enabled: true, visibility: "all"};

export type ModelFormSubmit = {values: ModelFormInput; pullNow: boolean};

type Props = {
    isOpen: boolean;
    /** The model being edited, or null to add a new one. */
    editing: AdminModel | null;
    installed: OllamaModel[];
    isSaving: boolean;
    onClose: () => void;
    onSubmit: (submit: ModelFormSubmit) => void;
};

export default function ModelFormDialog({isOpen, editing, installed, isSaving, onClose, onSubmit}: Props) {
    // The parent remounts this component (key) whenever it opens, so state starts from props.
    const [values, setValues] = useState<ModelFormInput>(editing ? {
        id: editing.id, displayName: editing.displayName, contextWindow: editing.contextWindow,
        supportsTools: editing.supportsTools, enabled: editing.enabled, visibility: editing.visibility,
    } : EMPTY);
    const [pullNow, setPullNow] = useState(false);
    const [touched, setTouched] = useState(false);

    const parsed = modelFormSchema.safeParse(values);
    const error = (field: keyof ModelFormInput) =>
        touched && !parsed.success ? parsed.error.issues.find(i => i.path[0] === field)?.message : undefined;
    const set = <K extends keyof ModelFormInput>(key: K, value: ModelFormInput[K]) => setValues(v => ({...v, [key]: value}));

    function submit() {
        setTouched(true);
        if (parsed.success) onSubmit({values: parsed.data, pullNow});
    }

    return (
        <Dialog
            isOpen={isOpen}
            onClose={onClose}
            title={editing ? `Edit ${editing.displayName}` : "Add model"}
            footer={<>
                <Button variant="secondary" onPress={onClose}>Cancel</Button>
                <Button isLoading={isSaving} onPress={submit}>{editing ? "Save" : "Add"}</Button>
            </>}
        >
            <div className="flex flex-col gap-4">
                <TextInput
                    label="Model id (Ollama tag)"
                    description="For example qwen3:8b"
                    value={values.id}
                    onValueChange={(v) => set("id", v)}
                    isDisabled={editing !== null}
                    isInvalid={!!error("id")}
                    errorMessage={error("id")}
                />
                {editing === null && installed.length > 0 && (
                    <div className="flex flex-wrap gap-2" aria-label="Installed models">
                        {installed.map(m => (
                            <Button key={m.name} size="sm" variant="ghost" onPress={() => setValues(v => ({
                                ...v, id: m.name, displayName: v.displayName || m.name,
                            }))}>{m.name}</Button>
                        ))}
                    </div>
                )}
                <TextInput
                    label="Display name"
                    value={values.displayName}
                    onValueChange={(v) => set("displayName", v)}
                    isInvalid={!!error("displayName")}
                    errorMessage={error("displayName")}
                />
                <TextInput
                    label="Context window (tokens)"
                    inputMode="numeric"
                    value={Number.isNaN(values.contextWindow) ? "" : String(values.contextWindow)}
                    onValueChange={(v) => set("contextWindow", v.trim() === "" ? Number.NaN : Number(v))}
                    isInvalid={!!error("contextWindow")}
                    errorMessage={error("contextWindow")}
                />
                <SelectField
                    label="Visibility"
                    options={[{id: "all", label: "Everyone"}, {id: "adminsOnly", label: "Admins only"}]}
                    value={values.visibility}
                    onChange={(v) => set("visibility", v as ModelFormInput["visibility"])}
                />
                <Switch isSelected={values.supportsTools} onValueChange={(v) => set("supportsTools", v)}>
                    Supports tool calling (required for web search)
                </Switch>
                <Switch isSelected={values.enabled} onValueChange={(v) => set("enabled", v)}>Enabled</Switch>
                {editing === null && (
                    <Switch isSelected={pullNow} onValueChange={setPullNow}>Pull the model into Ollama now</Switch>
                )}
            </div>
        </Dialog>
    );
}
