from django.http import JsonResponse


def me(request):
    return JsonResponse({"id": request.user.id})
