import {useForm} from "react-hook-form";
import {zodResolver} from "@hookform/resolvers/zod";
import {Profile} from "@/lib/types";
import {useTransition} from "react";
import {useRouter} from "next/navigation";
import {editProfile} from "@/lib/actions/profile-actions";
import {handleError, successToast} from "@/lib/util";
import {editProfileSchema, EditProfileSchema} from "@/lib/schemas/editProfileSchema";
import {Button} from '@/components/ui/Button';
import {TextInput, TextAreaField} from '@/components/ui/Field';

type Props = {
    profile: Profile;
    setEditMode: (value: boolean) => void;
}

export default function EditProfileForm({profile, setEditMode}: Props) {
    const [pending, startTransition] = useTransition();
    const router = useRouter();
    const {register, handleSubmit, formState: {isSubmitting, errors, isValid}} = useForm<EditProfileSchema>({
        resolver: zodResolver(editProfileSchema),
        mode: 'onTouched',
        defaultValues: {
            displayName: profile.displayName,
            description: profile.description
        }
    })

    const onSubmit = (data: EditProfileSchema) => {
        startTransition(async () => {
            const {error} = await editProfile(profile.userId, data);
            if (error) {
                handleError(error);
                return;
            }
            successToast('Profile successfully updated');
            setEditMode(false);
            router.refresh();
        })
    }

    return (
        <form onSubmit={handleSubmit(onSubmit)} className='flex flex-col gap-5'>
            <TextInput
                {...register('displayName')}
                label='Display name'
                inputClassName='text-lg'
                labelClassName='text-base'
                isInvalid={!!errors.displayName}
                errorMessage={errors.displayName?.message}
            />
            <TextAreaField
                {...register('description')}
                label='Description'
                rows={6}
                inputClassName='text-lg'
                labelClassName='text-base'
                isInvalid={!!errors.description}
                errorMessage={errors.description?.message}
            />
            <Button
                isLoading={isSubmitting || pending}
                isDisabled={isSubmitting || !isValid}
                size='lg'
                className='w-fit'
                type='submit'
            >Submit</Button>
        </form>
    );
}