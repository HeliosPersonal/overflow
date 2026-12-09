'use client';

import {useTransition} from "react";
import {useRouter} from "next/navigation";
import {deleteQuestion} from "@/lib/actions/question-actions";
import {handleError} from "@/lib/util";
import {Button} from '@/components/ui/Button';

type Props = {
    questionId: string;
    size?: 'sm' | 'md' | 'lg';
}

export default function DeleteQuestionButton({ questionId, size = 'sm' }: Props) {
    const [pending, startTransition] = useTransition();
    const router = useRouter();
    
    const handleDelete = () => {
        startTransition(async () => {
            const {error} = await deleteQuestion(questionId);
            if (error) handleError(error);
            router.push('/questions');
        })
    }
    
    return (
        <Button
            size={size}
            variant='outline'
            className='text-danger border-danger'
            isLoading={pending}
            onPress={handleDelete}
        >
            Delete
        </Button>
    );
}