package authz.unsafe

deny if input.user.role == role

review if input.user.role == __slot_3__
