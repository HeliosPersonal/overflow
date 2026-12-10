'use client';

import {useState, type KeyboardEvent} from "react";
import {ArrowUp, Globe, Square} from "lucide-react";
import {Button} from "@/components/ui/Button";
import {TextAreaField} from "@/components/ui/Field";
import {Surface} from "@/components/ui/Surface";
import ModelSelect from "@/components/chat/ModelSelect";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {MAX_MESSAGE_CHARS} from "@/lib/schemas/chat";
import type {ChatModel} from "@/lib/types/chat";

type Props = {
    models: ChatModel[];
    modelId: string;
    onModelChange: (modelId: string) => void;
    /** `clear` empties the textarea; call it once the message was accepted (keeps the text on failures). */
    onSend: (text: string, clear: () => void) => void;
    onStop?: () => void;
    isStreaming?: boolean;
    /** Disables sending while a send is in flight outside the stream (e.g. topic creation). */
    busy?: boolean;
    initialText?: string;
    autoFocus?: boolean;
    /** Selected model supports tool calling; the web search toggle is disabled (with a hint) otherwise. */
    supportsTools?: boolean;
};

export default function Composer({models, modelId, onModelChange, onSend, onStop, isStreaming = false, busy = false, initialText = "", autoFocus, supportsTools = false}: Props) {
    const webSearch = useChatStore(s => s.webSearch);
    const setWebSearch = useChatStore(s => s.setWebSearch);
    const [text, setText] = useState(initialText);
    const trimmed = text.trim();
    const tooLong = text.length > MAX_MESSAGE_CHARS;
    const canSend = trimmed.length > 0 && !tooLong && !isStreaming && !busy && modelId !== "";

    function submit() {
        if (!canSend) return;
        onSend(trimmed, () => setText(""));
    }

    function onKeyDown(e: KeyboardEvent<HTMLTextAreaElement>) {
        // Enter sends, Shift+Enter inserts a newline; ignore Enter while an IME composition is active.
        if (e.key === "Enter" && !e.shiftKey && !e.nativeEvent.isComposing) {
            e.preventDefault();
            submit();
        }
    }

    return (
        <Surface level={2} className="flex flex-col gap-2 p-3">
            <TextAreaField
                aria-label="Message"
                placeholder="Message the model…  (Enter to send, Shift+Enter for a new line)"
                rows={3}
                value={text}
                onValueChange={setText}
                onKeyDown={onKeyDown}
                autoFocus={autoFocus}
                isInvalid={tooLong}
                errorMessage={tooLong ? `Message is too long (${text.length}/${MAX_MESSAGE_CHARS})` : undefined}
            />
            <div className="flex items-center justify-between gap-3">
                <div className="flex items-center gap-2">
                    <ModelSelect models={models} value={modelId} onChange={onModelChange} className="w-56"/>
                    {/* Always shown so users can see why search is missing; disabled for models without tool calling. */}
                    <span title={supportsTools ? undefined : "This model can't search the web. Pick a model that supports tool calling."}>
                        <Button
                            size="sm"
                            variant={supportsTools && webSearch ? "secondary" : "ghost"}
                            aria-pressed={supportsTools && webSearch}
                            isDisabled={isStreaming || !supportsTools}
                            startContent={<Globe className="h-4 w-4"/>}
                            onPress={() => setWebSearch(!webSearch)}
                        >
                            Web search
                        </Button>
                    </span>
                </div>
                {isStreaming ? (
                    <Button isIconOnly aria-label="Stop generating" variant="secondary" onPress={onStop}>
                        <Square className="h-4 w-4"/>
                    </Button>
                ) : (
                    <Button isIconOnly aria-label="Send message" isDisabled={!canSend} onPress={submit}>
                        <ArrowUp className="h-4 w-4"/>
                    </Button>
                )}
            </div>
        </Surface>
    );
}
