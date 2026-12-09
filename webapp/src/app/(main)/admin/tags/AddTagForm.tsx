'use client';

import {useForm} from "react-hook-form";
import {zodResolver} from "@hookform/resolvers/zod";
import {Plus} from "lucide-react";
import {tagSchema, TagSchema} from "@/lib/schemas/tagSchema";
import {Button} from '@/components/ui/Button';
import {TextInput, TextAreaField} from '@/components/ui/Field';

export default function AddTagForm({isPending, onAdd}: {
    isPending: boolean;
    /** Called with valid form data; the form resets itself via the returned callback. */
    onAdd: (data: TagSchema, reset: () => void) => void;
}) {
    const form = useForm<TagSchema>({
        resolver: zodResolver(tagSchema),
        mode: 'onTouched',
        defaultValues: {name: '', slug: '', description: ''}
    });
    const {errors} = form.formState;

    return (
        <form onSubmit={form.handleSubmit(data => onAdd(data, () => form.reset()))}
              className='flex flex-col gap-3 p-5 rounded-xl border border-default-200 bg-default-50'>
            <h2 className='text-lg font-semibold'>Add new tag</h2>
            <div className='grid grid-cols-2 gap-3'>
                <TextInput
                    {...form.register('name')}
                    label='Name'
                    placeholder='e.g. TypeScript'
                    isInvalid={!!errors.name}
                    errorMessage={errors.name?.message}
                />
                <TextInput
                    {...form.register('slug')}
                    label='Slug'
                    placeholder='e.g. typescript'
                    isInvalid={!!errors.slug}
                    errorMessage={errors.slug?.message}
                />
            </div>
            <TextAreaField
                {...form.register('description')}
                label='Description'
                placeholder='A brief description of the tag...'
                rows={2}
                isInvalid={!!errors.description}
                errorMessage={errors.description?.message}
            />
            <div className='flex justify-end'>
                <Button
                    type='submit'
                    startContent={<Plus className='h-4 w-4'/>}
                    isLoading={isPending}
                    isDisabled={!form.formState.isValid}
                >
                    Add tag
                </Button>
            </div>
        </form>
    );
}
